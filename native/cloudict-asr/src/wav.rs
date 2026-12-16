// SPDX-License-Identifier: GPL-3.0-or-later
//! Reads a WAV file as mono audio, so the whole path from audio to words can be tested
//! without a microphone.

use std::path::Path;

pub fn read(path: &Path) -> Result<(Vec<f32>, u32), String> {
    let data = std::fs::read(path).map_err(|e| format!("{}: {e}", path.display()))?;
    parse(&data).ok_or_else(|| format!("{}: not a 16-bit or float WAV file", path.display()))
}

fn parse(data: &[u8]) -> Option<(Vec<f32>, u32)> {
    if data.len() < 12 || &data[..4] != b"RIFF" || &data[8..12] != b"WAVE" {
        return None;
    }

    let u16_at = |b: &[u8], i: usize| Some(u16::from_le_bytes(b.get(i..i + 2)?.try_into().ok()?));
    let u32_at = |b: &[u8], i: usize| Some(u32::from_le_bytes(b.get(i..i + 4)?.try_into().ok()?));

    let (mut format, mut channels, mut rate, mut bits) = (0u16, 0u16, 0u32, 0u16);
    let mut samples = None;
    let mut at = 12;
    while at + 8 <= data.len() {
        let id = &data[at..at + 4];
        let size = u32_at(data, at + 4)? as usize;
        let body = &data[at + 8..data.len().min(at + 8 + size)];
        if id == b"fmt " {
            format = u16_at(body, 0)?;
            channels = u16_at(body, 2)?;
            rate = u32_at(body, 4)?;
            bits = u16_at(body, 14)?;
            if format == 0xFFFE {
                format = u16_at(body, 24)?; // WAVE_FORMAT_EXTENSIBLE: the real format follows
            }
        } else if id == b"data" {
            samples = Some(body);
        }
        at += 8 + size + (size & 1);
    }

    let body = samples?;
    let all: Vec<f32> = match (format, bits) {
        (1, 16) => body.chunks_exact(2).map(|b| f32::from(i16::from_le_bytes([b[0], b[1]])) / 32768.0).collect(),
        (3, 32) => body.chunks_exact(4).map(|b| f32::from_le_bytes([b[0], b[1], b[2], b[3]])).collect(),
        _ => return None,
    };
    let channels = usize::from(channels.max(1));
    let mono = all.chunks(channels).map(|f| f.iter().sum::<f32>() / channels as f32).collect();
    (rate > 0).then_some((mono, rate))
}
