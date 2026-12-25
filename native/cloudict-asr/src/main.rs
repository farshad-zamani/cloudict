// SPDX-License-Identifier: GPL-3.0-or-later
//! cloudict-asr: Cloudict's on-device speech recognition.
//!
//! The microphone and the tinyasr engine (the one Telegram's apps use), driven over
//! stdin/stdout with one JSON object per line. Cloudict starts it, tells it which model to
//! load, and reads the words back. It runs as its own program, touches no network, and exits
//! when Cloudict closes its stdin.
//!
//! The settings follow Telegram Desktop: up to four threads on the fast cores, a beam of four
//! (two on machines with fewer than four cores) for the full-context pass.

mod capture;
mod protocol;
mod resample;
mod wav;

use std::collections::VecDeque;
use std::io::BufRead;
use std::path::{Path, PathBuf};
use std::sync::mpsc::{self, Receiver, Sender};
use std::time::{Duration, Instant};

use tinyasr::{Files, Models, Options, Session};

use protocol::{Command, Event, PROTOCOL, emit};
use resample::Resampler;

const RATE: u32 = tinyasr::SAMPLE_RATE;

/// Audio handed to the recognizer in one call, so results keep coming while a backlog is
/// being worked off.
const PIECE: usize = RATE as usize / 1000 * 320;

/// What wakes the engine thread. The number on audio tells which source it came from, so
/// nothing from a closed microphone is heard by the next session.
pub enum Msg {
    Command(Command),
    BadCommand(String),
    Audio(u64, Vec<f32>),
    StreamError(u64, cpal::ErrorKind, String),
    SourceEnded(u64),
    /// stdin closed: Cloudict is gone.
    Closed,
}

fn main() {
    if std::env::args().any(|a| a == "--version") {
        println!("cloudict-asr {} (tinyasr {})", env!("CARGO_PKG_VERSION"), tinyasr::version());
        return;
    }

    let (tx, rx) = mpsc::channel();
    read_commands(tx.clone());
    emit(&Event::Ready { protocol: PROTOCOL, engine: tinyasr::version() });

    // Nothing else can happen before a model is loaded.
    let (models, lang) = loop {
        match rx.recv() {
            Ok(Msg::Command(Command::Load { model, vad, lang })) => match load(&model, &vad, &lang) {
                Ok(loaded) => break loaded,
                Err(message) => emit(&Event::Error { code: "model", message }),
            },
            Ok(Msg::Command(Command::Quit)) | Ok(Msg::Closed) | Err(_) => return,
            Ok(Msg::Command(_)) => {
                emit(&Event::Error { code: "protocol", message: "load a model first".into() })
            }
            Ok(Msg::BadCommand(message)) => emit(&Event::Error { code: "protocol", message }),
            Ok(_) => {}
        }
    };

    serve(&models, &lang, &tx, &rx);
}

fn read_commands(tx: Sender<Msg>) {
    std::thread::spawn(move || {
        for line in std::io::stdin().lock().lines() {
            let Ok(line) = line else { break };
            let line = line.trim_start_matches('\u{feff}').trim();
            if line.is_empty() {
                continue;
            }
            let msg = match serde_json::from_str(line) {
                Ok(command) => Msg::Command(command),
                Err(error) => Msg::BadCommand(error.to_string()),
            };
            if tx.send(msg).is_err() {
                break;
            }
        }
        let _ = tx.send(Msg::Closed);
    });
}

fn load(model: &Path, vad: &Path, lang: &str) -> Result<(Models, String), String> {
    let read = |path: &Path| std::fs::read(path).map_err(|e| format!("{}: {e}", path.display()));
    let asr = read(model)?;
    let vad = read(vad)?;
    let mut models = Models::load(Files { asr: &asr, vad: &vad }).map_err(str::to_string)?;
    models.set_threads(cores().clamp(1, 4));

    let langs: Vec<String> = models.langs().iter().map(|c| c.to_string()).collect();
    let chosen = pick_language(&langs, lang).ok_or_else(|| format!("the model has no language {lang}"))?;
    emit(&Event::Loaded { lang: chosen.clone(), langs });
    Ok((models, chosen))
}

/// The fast, physical cores, as near as the standard library can tell.
fn cores() -> usize {
    let logical = std::thread::available_parallelism().map_or(2, |n| n.get());
    let physical = if cfg!(target_arch = "x86_64") { logical / 2 } else { logical };
    physical.max(1)
}

fn beam() -> usize {
    if cores() < 4 { 2 } else { 4 }
}

/// The model's code for the dictation language: the exact one, else the usual script of it.
fn pick_language(langs: &[String], wanted: &str) -> Option<String> {
    let base = |c: &str| c.split(['-', '_']).next().unwrap_or_default().to_ascii_lowercase();
    let exact = |wanted: &str| langs.iter().find(|c| c.eq_ignore_ascii_case(wanted));

    if let Some(code) = exact(wanted) {
        return Some(code.clone());
    }
    let language = base(wanted);
    let usual = match language.as_str() {
        "zh" => "zh-Hans",
        "sr" => "sr-Cyrl",
        "uz" => "uz-Latn",
        _ => language.as_str(),
    };
    exact(usual).or_else(|| langs.iter().find(|c| base(c) == language)).cloned()
}

struct Listening<'m> {
    session: Session<'m>,
    capture: Option<capture::Capture>,
    resampler: Resampler,
    /// Which source's audio belongs to this session.
    source: u64,
    /// 16 kHz samples the recognizer has heard.
    heard: u64,
    reopened: Vec<Instant>,
}

impl Listening<'_> {
    fn feed(&mut self, audio: &[f32]) {
        let mut pcm = Vec::new();
        self.resampler.push(audio, &mut pcm);
        for piece in pcm.chunks(PIECE) {
            self.heard += piece.len() as u64;
            let events = self.session.push(piece);
            self.report(events);
        }
    }

    fn ms(&self) -> u64 {
        self.heard * 1000 / u64::from(RATE)
    }

    fn report(&self, events: Vec<tinyasr::Event>) {
        let ms = self.ms();
        let words = |w: Vec<tinyasr::Word>| w.into_iter().map(protocol::Word::from).collect();
        for event in events {
            match event {
                tinyasr::Event::Commit(w) => emit(&Event::Commit { ms, words: words(w) }),
                tinyasr::Event::Partial { open, tail } => {
                    emit(&Event::Partial { ms, open: words(open), tail: words(tail) })
                }
                _ => {}
            }
        }
    }

    /// Closes the microphone and settles the last words.
    fn finish(mut self) {
        self.capture = None;
        let events = self.session.finish();
        self.report(events);
        emit(&Event::Stopped { ms: self.ms() });
    }
}

fn serve(models: &Models, lang: &str, tx: &Sender<Msg>, rx: &Receiver<Msg>) {
    let mut active: Option<Listening> = None;
    let mut sources = 0u64;
    let mut later: VecDeque<Msg> = VecDeque::new();

    loop {
        let msg = match later.pop_front() {
            Some(msg) => msg,
            None => match rx.recv() {
                Ok(msg) => msg,
                Err(_) => return,
            },
        };

        match msg {
            Msg::Audio(source, mut audio) => {
                // Take everything already waiting in one go: decoding may have fallen behind.
                while later.is_empty() {
                    match rx.try_recv() {
                        Ok(Msg::Audio(s, more)) if s == source => audio.extend(more),
                        Ok(other) => later.push_back(other),
                        Err(_) => break,
                    }
                }
                if let Some(listening) = active.as_mut().filter(|l| l.source == source) {
                    listening.feed(&audio);
                }
            }

            Msg::Command(Command::Start { file, realtime }) => {
                if let Some(old) = active.take() {
                    old.finish();
                }
                sources += 1;
                match start(models, lang, tx, sources, file, realtime) {
                    Ok(listening) => active = Some(listening),
                    Err((code, message)) => emit(&Event::Error { code, message }),
                }
            }

            Msg::Command(Command::Stop) => match active.take() {
                Some(mut listening) => {
                    // What the microphone delivered before it closed still counts.
                    listening.capture = None;
                    for msg in std::mem::take(&mut later).into_iter().chain(rx.try_iter()) {
                        match msg {
                            Msg::Audio(s, audio) if s == listening.source => listening.feed(&audio),
                            Msg::Audio(..) | Msg::StreamError(..) | Msg::SourceEnded(_) => {}
                            other => later.push_back(other),
                        }
                    }
                    listening.finish();
                }
                None => emit(&Event::Stopped { ms: 0 }),
            },

            Msg::SourceEnded(source) => {
                if active.as_ref().is_some_and(|l| l.source == source) {
                    if let Some(listening) = active.take() {
                        listening.finish();
                    }
                }
            }

            Msg::StreamError(source, kind, message) => {
                if active.as_ref().is_none_or(|l| l.source != source) {
                    continue;
                }
                // The stream carries on by itself through these.
                if matches!(
                    kind,
                    cpal::ErrorKind::DeviceChanged | cpal::ErrorKind::Xrun | cpal::ErrorKind::RealtimeDenied
                ) {
                    continue;
                }
                let Some(mut listening) = active.take() else { continue };
                sources += 1;
                match reopen(&mut listening, tx, sources, &message) {
                    Ok(()) => active = Some(listening),
                    Err((code, message)) => {
                        emit(&Event::Error { code, message });
                        listening.finish();
                    }
                }
            }

            Msg::Command(Command::Load { .. }) => {
                emit(&Event::Error { code: "protocol", message: "a model is already loaded".into() })
            }
            Msg::BadCommand(message) => emit(&Event::Error { code: "protocol", message }),
            Msg::Command(Command::Quit) | Msg::Closed => return,
        }
    }
}

fn start<'m>(
    models: &'m Models,
    lang: &str,
    tx: &Sender<Msg>,
    source: u64,
    file: Option<PathBuf>,
    realtime: bool,
) -> Result<Listening<'m>, capture::Failure> {
    let options = Options { beam: beam(), ..Options::default() };
    let session = Session::new(models, lang, options).map_err(|e| ("model", e))?;

    let (capture, rate) = match file {
        Some(path) => {
            let (audio, rate) = wav::read(&path).map_err(|e| ("file", e))?;
            play(audio, rate, realtime, tx.clone(), source);
            emit(&Event::Listening { device: path.display().to_string(), rate });
            (None, rate)
        }
        None => {
            let capture = capture::open(tx, source)?;
            emit(&Event::Listening { device: capture.device.clone(), rate: capture.rate });
            let rate = capture.rate;
            (Some(capture), rate)
        }
    };

    Ok(Listening {
        session,
        capture,
        resampler: Resampler::new(rate, RATE),
        source,
        heard: 0,
        reopened: Vec::new(),
    })
}

/// The default microphone changed or went away: open whatever is the default now, unless it
/// keeps failing.
fn reopen(listening: &mut Listening, tx: &Sender<Msg>, source: u64, why: &str) -> Result<(), capture::Failure> {
    listening.capture = None;
    listening.reopened.retain(|at| at.elapsed() < Duration::from_secs(10));
    if listening.reopened.len() >= 3 {
        return Err(("microphone", why.to_string()));
    }
    listening.reopened.push(Instant::now());

    let capture = capture::open(tx, source)?;
    emit(&Event::Listening { device: capture.device.clone(), rate: capture.rate });
    listening.resampler = Resampler::new(capture.rate, RATE);
    listening.source = source;
    listening.capture = Some(capture);
    Ok(())
}

/// Feeds a file as if it were the microphone.
fn play(audio: Vec<f32>, rate: u32, realtime: bool, tx: Sender<Msg>, source: u64) {
    std::thread::spawn(move || {
        for piece in audio.chunks(rate as usize / 25) {
            if realtime {
                std::thread::sleep(Duration::from_millis(40));
            }
            if tx.send(Msg::Audio(source, piece.to_vec())).is_err() {
                return;
            }
        }
        let _ = tx.send(Msg::SourceEnded(source));
    });
}

#[cfg(test)]
mod tests {
    use super::*;

    fn codes(list: &[&str]) -> Vec<String> {
        list.iter().map(|c| c.to_string()).collect()
    }

    #[test]
    fn picks_the_model_language() {
        assert_eq!(pick_language(&codes(&["en", "ru", "uk"]), "uk"), Some("uk".into()));
        assert_eq!(pick_language(&codes(&["zh-Hant", "zh-Hans"]), "zh"), Some("zh-Hans".into()));
        assert_eq!(pick_language(&codes(&["ja", "ja-Hira"]), "ja"), Some("ja".into()));
        assert_eq!(pick_language(&codes(&["ku-Sorani", "ku-Kurmanji"]), "ku"), Some("ku-Sorani".into()));
        assert_eq!(pick_language(&codes(&["fr", "de"]), "fa"), None);
    }
}
