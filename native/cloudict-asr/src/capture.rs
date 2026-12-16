// SPDX-License-Identifier: GPL-3.0-or-later
//! The default microphone, mixed down to mono and handed to the engine thread.

use std::sync::mpsc::Sender;

use cpal::traits::{DeviceTrait, HostTrait, StreamTrait};
use cpal::{FromSample, SampleFormat, SizedSample, StreamConfig};

use crate::Msg;

pub struct Capture {
    /// Dropping it closes the microphone.
    pub _stream: cpal::Stream,
    pub device: String,
    pub rate: u32,
}

/// (error code Cloudict understands, what happened)
pub type Failure = (&'static str, String);

pub fn open(tx: &Sender<Msg>, source: u64) -> Result<Capture, Failure> {
    let device = cpal::default_host()
        .default_input_device()
        .ok_or(("no-microphone", "no recording device".to_string()))?;
    let name = device.description().map(|d| d.name().to_string()).unwrap_or_default();
    let supported = device.default_input_config().map_err(failure)?;
    let rate = supported.sample_rate();
    let channels = usize::from(supported.channels().max(1));
    let config = supported.config();
    let tx = tx.clone();

    let stream = match supported.sample_format() {
        SampleFormat::F32 => build::<f32>(&device, config, channels, tx, source),
        SampleFormat::I16 => build::<i16>(&device, config, channels, tx, source),
        SampleFormat::U16 => build::<u16>(&device, config, channels, tx, source),
        SampleFormat::I24 => build::<cpal::I24>(&device, config, channels, tx, source),
        SampleFormat::I32 => build::<i32>(&device, config, channels, tx, source),
        SampleFormat::I8 => build::<i8>(&device, config, channels, tx, source),
        SampleFormat::U8 => build::<u8>(&device, config, channels, tx, source),
        other => return Err(("microphone", format!("unsupported sample format {other}"))),
    }
    .map_err(failure)?;
    stream.play().map_err(failure)?;

    Ok(Capture { _stream: stream, device: name, rate })
}

fn failure(error: cpal::Error) -> Failure {
    let code = match error.kind() {
        cpal::ErrorKind::PermissionDenied => "mic-denied",
        cpal::ErrorKind::DeviceNotAvailable => "no-microphone",
        _ => "microphone",
    };
    (code, error.to_string())
}

fn build<T>(
    device: &cpal::Device,
    config: StreamConfig,
    channels: usize,
    tx: Sender<Msg>,
    source: u64,
) -> Result<cpal::Stream, cpal::Error>
where
    T: SizedSample,
    f32: FromSample<T>,
{
    let errors = tx.clone();
    device.build_input_stream(
        config,
        move |data: &[T], _: &cpal::InputCallbackInfo| {
            let mono: Vec<f32> = data
                .chunks(channels)
                .map(|frame| {
                    frame.iter().map(|&s| <f32 as FromSample<T>>::from_sample_(s)).sum::<f32>()
                        / channels as f32
                })
                .collect();
            let _ = tx.send(Msg::Audio(source, mono));
        },
        move |error: cpal::Error| {
            let _ = errors.send(Msg::StreamError(source, error.kind(), error.to_string()));
        },
        None,
    )
}
