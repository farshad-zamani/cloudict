// SPDX-License-Identifier: GPL-3.0-or-later
//! The line protocol: one JSON object per line, commands in on stdin and events out on stdout.
//! Cloudict's side of it is OfflineSpeechEngine.cs.

use std::io::Write;
use std::path::PathBuf;

use serde::{Deserialize, Serialize};

/// Bumped when a change would break the other side.
pub const PROTOCOL: u32 = 1;

#[derive(Debug, Deserialize)]
#[serde(tag = "cmd", rename_all = "lowercase")]
pub enum Command {
    /// Load the recognizer and the voice-activity model; recognize in `lang`. Once per run.
    Load { model: PathBuf, vad: PathBuf, lang: String },
    /// Start listening to the default microphone, or to a WAV file (for testing).
    Start {
        #[serde(default)]
        file: Option<PathBuf>,
        #[serde(default)]
        realtime: bool,
    },
    /// Stop listening and settle the last words.
    Stop,
    Quit,
}

#[derive(Serialize)]
pub struct Word {
    pub t: String,
    pub s: f32,
    pub e: f32,
    /// Written without a space before it (Chinese, Japanese, Khmer).
    #[serde(skip_serializing_if = "std::ops::Not::not")]
    pub j: bool,
}

impl From<tinyasr::Word> for Word {
    fn from(word: tinyasr::Word) -> Word {
        Word { t: word.text, s: word.start, e: word.end, j: word.join }
    }
}

#[derive(Serialize)]
#[serde(tag = "event", rename_all = "lowercase")]
pub enum Event {
    Ready { protocol: u32, engine: u32 },
    Loaded { lang: String, langs: Vec<String> },
    Listening { device: String, rate: u32 },
    /// Final words: they never change. `ms` is how much audio has been heard.
    Commit { ms: u64, words: Vec<Word> },
    /// The words still being worked out, replacing the previous partial.
    Partial { ms: u64, open: Vec<Word>, tail: Vec<Word> },
    Stopped { ms: u64 },
    Error { code: &'static str, message: String },
}

pub fn emit(event: &Event) {
    let mut out = std::io::stdout().lock();
    let sent = serde_json::to_writer(&mut out, event).is_ok()
        && out.write_all(b"\n").is_ok()
        && out.flush().is_ok();
    if !sent {
        std::process::exit(0); // nobody is reading: Cloudict is gone
    }
}
