// SPDX-License-Identifier: GPL-3.0-or-later
//! Converts microphone audio to the recognizer's 16 kHz with a windowed-sinc low-pass filter,
//! so that nothing above 8 kHz folds back into the speech band.

use std::f64::consts::PI;

/// Zero crossings of the sinc on each side of a sample: how sharp the filter is.
const CROSSINGS: f64 = 16.0;

pub struct Resampler {
    /// Input samples per output sample.
    step: f64,
    /// Cut-off as a fraction of the input's Nyquist frequency.
    cutoff: f64,
    /// Filter half-width in input samples.
    half: f64,
    buffer: Vec<f32>,
    /// Position of the next output sample within `buffer`.
    at: f64,
}

impl Resampler {
    pub fn new(from: u32, to: u32) -> Resampler {
        let step = f64::from(from) / f64::from(to);
        let cutoff = (1.0 / step).min(1.0) * 0.945;
        let half = CROSSINGS / cutoff;
        let lead = half.ceil() as usize;
        Resampler { step, cutoff, half, buffer: vec![0.0; lead], at: lead as f64 }
    }

    /// Appends to `out` every output sample the input so far determines.
    pub fn push(&mut self, input: &[f32], out: &mut Vec<f32>) {
        if self.step == 1.0 {
            out.extend_from_slice(input);
            return;
        }

        self.buffer.extend_from_slice(input);
        while self.at + self.half < self.buffer.len() as f64 {
            let first = (self.at - self.half).ceil().max(0.0) as usize;
            let last = (self.at + self.half).floor() as usize;
            let (mut sum, mut weight) = (0.0f64, 0.0f64);
            for (offset, &sample) in self.buffer[first..=last].iter().enumerate() {
                let distance = (first + offset) as f64 - self.at;
                let x = distance * self.cutoff * PI;
                let sinc = if x.abs() < 1e-9 { 1.0 } else { x.sin() / x };
                let window = 0.5 + 0.5 * (PI * distance / self.half).cos();
                let h = sinc * window;
                sum += h * f64::from(sample);
                weight += h;
            }
            out.push((sum / weight) as f32);
            self.at += self.step;
        }

        // Forget the input no later output can reach.
        let done = ((self.at - self.half).floor() - 1.0).max(0.0) as usize;
        let done = done.min(self.buffer.len());
        self.buffer.drain(..done);
        self.at -= done as f64;
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn tone(hz: f64, rate: u32, seconds: f64) -> Vec<f32> {
        (0..(f64::from(rate) * seconds) as usize)
            .map(|n| (2.0 * PI * hz * n as f64 / f64::from(rate)).sin() as f32)
            .collect()
    }

    fn convert(input: &[f32], from: u32) -> Vec<f32> {
        let mut resampler = Resampler::new(from, 16_000);
        let mut out = Vec::new();
        for piece in input.chunks(441) {
            resampler.push(piece, &mut out);
        }
        out
    }

    fn rms(x: &[f32]) -> f64 {
        (x.iter().map(|&v| f64::from(v).powi(2)).sum::<f64>() / x.len() as f64).sqrt()
    }

    #[test]
    fn keeps_speech_frequencies() {
        for rate in [48_000u32, 44_100, 32_000, 22_050] {
            let out = convert(&tone(1000.0, rate, 1.0), rate);
            assert!((out.len() as i64 - 16_000).abs() < 100, "{rate}: {} samples", out.len());
            let level = rms(&out[200..out.len() - 200]);
            assert!((level - 0.707).abs() < 0.02, "{rate}: {level}");
        }
    }

    #[test]
    fn removes_what_would_alias() {
        let out = convert(&tone(12_000.0, 48_000, 1.0), 48_000);
        assert!(rms(&out[200..out.len() - 200]) < 0.02);
    }

    #[test]
    fn passes_16_khz_through() {
        let input = tone(440.0, 16_000, 0.1);
        assert_eq!(convert(&input, 16_000), input);
    }
}
