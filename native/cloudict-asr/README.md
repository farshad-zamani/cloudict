# cloudict-asr

Cloudict's on-device speech recognition: a small program that listens to the microphone with
[tinyasr](https://github.com/dkaraush/tinyasr), an on-device AI speech recognizer, and reports the
words to Cloudict over stdin/stdout.

It is a separate program with its own license. Cloudict itself is MIT; this folder, and the
`cloudict-asr` executable built from it, are **GPL-3.0-or-later** (see [LICENSE](LICENSE)),
as tinyasr and its models are.

tinyasr is included in [`tinyasr/`](tinyasr) with a few fixes, listed in its README.

Third-party components: tinyasr (GPL-3.0-or-later), Silero VAD (MIT), cpal (Apache-2.0), serde
and serde_json (MIT or Apache-2.0).

## Build

```bash
cargo build --release
```

On Linux the ALSA development package is needed (`libasound2-dev` / `alsa-lib-devel`).

The protocol Cloudict uses is described in `src/protocol.rs`.
