using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Cloudict.Speech.Offline
{
    /// <summary>
    /// Downloads the offline language models and keeps them on disk.
    ///
    /// <para>A file is in place only once it is whole and its hash matches: it is downloaded and
    /// unpacked beside its final name and moved there last, so an interrupted download leaves
    /// nothing a later run would mistake for a model.</para>
    /// </summary>
    public sealed class OfflineModelStore
    {
        private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(60);

        private readonly HttpClient _http;
        private readonly SemaphoreSlim _downloading = new(1, 1);
        private readonly Func<string, OfflineModelFile> _modelFor;
        private readonly OfflineModelFile _vad;

        public OfflineModelStore(string directory, HttpMessageHandler handler = null)
            : this(directory, handler, OfflineModels.ForLanguage, OfflineModels.Vad)
        {
        }

        internal OfflineModelStore(string directory, HttpMessageHandler handler,
            Func<string, OfflineModelFile> modelFor, OfflineModelFile vad)
        {
            _modelFor = modelFor;
            _vad = vad;
            Folder = directory ?? throw new ArgumentNullException(nameof(directory));
            _http = handler == null ? new HttpClient() : new HttpClient(handler);
            _http.Timeout = Timeout.InfiniteTimeSpan; // a large file on a slow line; stalls are caught per read
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("Cloudict");
        }

        public string Folder { get; }

        /// <summary>Raised after a model is downloaded or removed.</summary>
        public event EventHandler Changed;

        public string PathOf(OfflineModelFile file) => Path.Combine(Folder, file.FileName);

        /// <summary>The model a language uses, or null when there is none.</summary>
        public OfflineModelFile ModelFor(string language) => _modelFor(language);

        public OfflineModelFile Vad => _vad;

        public bool IsInstalled(string language)
        {
            var model = ModelFor(language);
            return model != null && File.Exists(PathOf(model)) && File.Exists(PathOf(Vad));
        }

        /// <summary>What a download for this language would fetch, in bytes; zero when it is installed.</summary>
        public long BytesToDownload(string language) => Missing(language).Sum(f => f.DownloadBytes);

        private IEnumerable<OfflineModelFile> Missing(string language)
        {
            var model = ModelFor(language);
            if (model == null) return Enumerable.Empty<OfflineModelFile>();
            return new[] { Vad, model }.Where(f => !File.Exists(PathOf(f)));
        }

        /// <summary>
        /// Downloads whatever the language still needs, reporting progress from 0 to 1. Throws on
        /// failure and on cancellation; nothing half-done is left behind.
        /// </summary>
        public async Task DownloadAsync(string language, IProgress<double> progress = null,
            CancellationToken cancel = default)
        {
            if (ModelFor(language) == null)
                throw new NotSupportedException($"No offline model for '{language}'.");

            await _downloading.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                Directory.CreateDirectory(Folder);
                var files = Missing(language).ToList();
                long total = files.Sum(f => f.DownloadBytes);
                long done = 0;

                foreach (var file in files)
                {
                    var before = done;
                    await FetchAsync(file, bytes => progress?.Report((double)(before + bytes) / total), cancel)
                        .ConfigureAwait(false);
                    done += file.DownloadBytes;
                }

                progress?.Report(1);
            }
            finally
            {
                _downloading.Release();
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }

        private async Task FetchAsync(OfflineModelFile file, Action<long> received, CancellationToken cancel)
        {
            var target = PathOf(file);
            var compressed = target + ".gz.part";
            var unpacked = target + ".part";

            try
            {
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                stall.CancelAfter(StallTimeout);

                using (var response = await _http.GetAsync(OfflineModels.Source + file.DownloadName,
                           HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    using var body = await response.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    using (var output = new FileStream(compressed, FileMode.Create, FileAccess.Write))
                    {
                        var buffer = new byte[64 * 1024];
                        long bytes = 0;
                        int read;
                        while ((read = await body.ReadAsync(buffer, stall.Token).ConfigureAwait(false)) > 0)
                        {
                            stall.CancelAfter(StallTimeout);
                            bytes += read;
                            if (bytes > file.DownloadBytes) break;
                            hash.AppendData(buffer, 0, read);
                            await output.WriteAsync(buffer.AsMemory(0, read), stall.Token).ConfigureAwait(false);
                            received(bytes);
                        }

                        if (bytes != file.DownloadBytes)
                            throw new InvalidDataException($"{file.DownloadName} arrived incomplete or altered.");
                    }

                    var actual = Convert.ToHexString(hash.GetHashAndReset());
                    if (!string.Equals(actual, file.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"{file.DownloadName} failed its checksum.");
                }

                using (var input = new GZipStream(File.OpenRead(compressed), CompressionMode.Decompress))
                using (var output = File.Create(unpacked))
                    await input.CopyToAsync(output, cancel).ConfigureAwait(false);

                File.Move(unpacked, target, overwrite: true);
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                throw new TimeoutException($"The download of {file.DownloadName} stalled.");
            }
            finally
            {
                TryDelete(compressed);
                TryDelete(unpacked);
            }
        }

        /// <summary>
        /// Removes a language's model, and the voice-activity model once nothing else is installed.
        /// Models shared between languages go for all of them.
        /// </summary>
        public void Delete(string language)
        {
            var model = ModelFor(language);
            if (model == null) return;

            TryDelete(PathOf(model));
            if (Directory.Exists(Folder) && !Directory.EnumerateFiles(Folder, "*.tzf").Any())
                TryDelete(PathOf(Vad));

            Changed?.Invoke(this, EventArgs.Empty);
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (IOException ex) { System.Diagnostics.Debug.WriteLine($"[OfflineModelStore] {ex.Message}"); }
            catch (UnauthorizedAccessException ex) { System.Diagnostics.Debug.WriteLine($"[OfflineModelStore] {ex.Message}"); }
        }
    }
}
