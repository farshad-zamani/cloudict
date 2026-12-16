using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Cloudict.Speech.Offline
{
    /// <summary>A recognized word with its time in the audio, in seconds.</summary>
    internal sealed record AsrWord(string Text, double Start, double End, bool Join = false);

    /// <summary>
    /// Turns the recognizer's live results into the two texts Cloudict needs: what is safe to type,
    /// and what to show while the user speaks.
    ///
    /// <para>The recognizer keeps re-reading the last sentence with more context, so words that are
    /// still "open" may change. Typed text cannot be taken back, so a word is released for typing
    /// only when it is final (committed at a sentence end or a pause), or when it has stopped
    /// changing: the same through the last updates, more than a second old and followed
    /// by further words. Released words never change again.</para>
    ///
    /// <para>Which words were already released is told by their place in the run of all words
    /// heard — final, then open, then the newest tail. Their times cannot tell it: the recognizer
    /// gives many words a length of a few hundredths of a second and moves them by several tenths
    /// between updates. So the last few released words are aligned with the words around their
    /// place, and a revision that joins, splits or changes one does not shift what follows.</para>
    /// </summary>
    internal sealed class LiveTranscript
    {
        /// <summary>Stands for "no space before this word" (Chinese, Japanese, Khmer).</summary>
        public const char JoinMarker = '⁣';

        private const double SettledAfterSeconds = 1.2;
        private const double StillSpeakingSeconds = 1.0;
        private const int WordsAfter = 2;
        private const int AgreeingUpdates = 2;

        private static readonly char[] Punctuation = ".,!?;:…،؛؟。，！？、".ToCharArray();

        private const int Remembered = 6;

        private readonly List<AsrWord> _released = new();   // since the last clear
        private readonly List<AsrWord> _history = new();    // the last released, across clears
        private readonly List<AsrWord> _final = new();      // committed, this session
        private readonly Queue<IReadOnlyList<AsrWord>> _previous = new();
        private IReadOnlyList<AsrWord> _open = Array.Empty<AsrWord>();
        private IReadOnlyList<AsrWord> _tail = Array.Empty<AsrWord>();
        private int _position;                              // how many words of the session are released
        private double _heard;

        /// <summary>Whether the recognizer's punctuation is kept.</summary>
        public bool KeepPunctuation { get; set; } = true;

        /// <summary>A new recognition session, with its own words and audio clock.</summary>
        public void Reset()
        {
            Clear();
            _final.Clear();
            _previous.Clear();
            _open = _tail = Array.Empty<AsrWord>();
            _history.Clear();
            _position = 0;
            _heard = 0;
        }

        /// <summary>How many words the released text holds since the last clear.</summary>
        public int ReleasedCount => _released.Count;

        /// <summary>Empties the released text, as if the text box was cleared.</summary>
        public void Clear() => _released.Clear();

        /// <summary>
        /// Removes the first <paramref name="count"/> released words — the ones already taken — and
        /// keeps any released since, so nothing said while they were being typed is lost.
        /// </summary>
        public void Clear(int count) => _released.RemoveRange(0, Math.Clamp(count, 0, _released.Count));

        public void Commit(IReadOnlyList<AsrWord> words, long heardMs)
        {
            _heard = heardMs / 1000.0;
            _final.AddRange(words);
            _open = _tail = Array.Empty<AsrWord>();     // the partial that follows replaces them

            for (var i = Next(_final); i < _final.Count; i++) Release(_final, i);
        }

        public void Partial(IReadOnlyList<AsrWord> open, IReadOnlyList<AsrWord> tail, long heardMs)
        {
            _heard = heardMs / 1000.0;
            _open = open;
            _tail = tail;

            var words = AllWords();
            var settling = _final.Count + open.Count;   // tail words are too new to settle
            for (var i = Next(words); i < settling; i++)
            {
                if (words.Count - i - 1 < WordsAfter
                    || _heard - words[i].End < SettledAfterSeconds
                    || !Unchanged(words, i))
                    break;
                Release(words, i);
            }

            _previous.Enqueue(words);
            while (_previous.Count > AgreeingUpdates) _previous.Dequeue();
        }

        /// <summary>
        /// Releases everything heard so far, for "send it all now" — except a newest word that may
        /// still be being spoken, which follows once it is whole.
        /// </summary>
        public void ReleaseAll()
        {
            var words = AllWords();
            var end = words.Count;
            if (_open.Count + _tail.Count > 0 && _heard - words[^1].Start < StillSpeakingSeconds) end--;
            for (var i = Next(words); i < end; i++) Release(words, i);
        }

        /// <summary>The words safe to type since the last clear.</summary>
        public string Released => Compose(_released, typing: true);

        /// <summary>Everything heard since the last clear, including words that may still change.</summary>
        public string Live
        {
            get
            {
                var words = AllWords();
                return Compose(_released.Concat(words.Skip(Next(words))), typing: false);
            }
        }

        private List<AsrWord> AllWords()
        {
            var words = new List<AsrWord>(_final.Count + _open.Count + _tail.Count);
            words.AddRange(_final);
            words.AddRange(_open);
            words.AddRange(_tail);
            return words;
        }

        private void Release(IReadOnlyList<AsrWord> words, int index)
        {
            _released.Add(words[index]);
            _history.Add(words[index]);
            if (_history.Count > Remembered) _history.RemoveAt(0);
            _position = index + 1;
        }

        /// <summary>
        /// Where the words not yet released begin in <paramref name="words"/>: the end of the best
        /// alignment of the last few released words with the words around their place. A revised,
        /// joined or split word costs a little; a match found elsewhere costs more for every
        /// second it is off.
        /// </summary>
        private int Next(IReadOnlyList<AsrWord> words)
        {
            if (_history.Count == 0) return 0;

            var last = _history[^1];
            var from = Math.Max(0, _position - 10);
            var to = Math.Min(words.Count, _position + 4);
            var span = to - from;
            if (span <= 0) return Math.Min(_position, words.Count);

            // score[k]: the released words so far against words ending just before from + k.
            var score = new double[span + 1];
            foreach (var released in _history)
            {
                var diagonal = score[0];
                score[0] -= 1;
                var bare = Bare(released.Text);
                for (var k = 1; k <= span; k++)
                {
                    var above = score[k];
                    score[k] = Math.Max(diagonal + Likeness(bare, Bare(words[from + k - 1].Text)),
                        Math.Max(above - 1, score[k - 1] - 1));
                    diagonal = above;
                }
            }

            var best = 1;
            var bestScore = double.NegativeInfinity;
            for (var k = 1; k <= span; k++)
            {
                var total = score[k]
                            - Math.Min(Math.Abs(words[from + k - 1].Start - last.Start), 3)
                            - Math.Abs(from + k - _position) * 0.1;
                if (total > bestScore) (best, bestScore) = (k, total);
            }

            // Nothing alike at all: new words are those that start after the last released one.
            if (bestScore < 0)
            {
                var index = 0;
                while (index < words.Count && words[index].Start <= last.Start + 0.15) index++;
                return index;
            }

            return from + best;
        }

        private static int Likeness(string released, string heard) =>
            released == heard ? 2
            : (released.Length >= 2 && heard.Contains(released, StringComparison.Ordinal))
              || (heard.Length >= 2 && released.Contains(heard, StringComparison.Ordinal)) ? 1
            : -1;

        private bool Unchanged(IReadOnlyList<AsrWord> words, int index)
        {
            if (_previous.Count < AgreeingUpdates) return false;

            var bare = Bare(words[index].Text);
            return _previous.All(update =>
                Enumerable.Range(index - 1, 3).Any(j => j >= 0 && j < update.Count && Bare(update[j].Text) == bare));
        }

        private string Compose(IEnumerable<AsrWord> words, bool typing)
        {
            var text = new StringBuilder();
            foreach (var word in words)
            {
                var shown = KeepPunctuation ? word.Text : word.Text.Trim(Punctuation);
                if (string.IsNullOrWhiteSpace(shown)) continue;

                if (typing)
                {
                    if (text.Length > 0) text.Append(' ');
                    if (word.Join) text.Append(JoinMarker);
                }
                else if (text.Length > 0 && !word.Join)
                {
                    text.Append(' ');
                }

                text.Append(shown);
            }

            return text.ToString();
        }

        private static string Bare(string word) =>
            word.Trim(Punctuation).Replace("‌", string.Empty).ToLowerInvariant();
    }
}
