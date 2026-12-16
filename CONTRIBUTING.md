# Contributing

Thanks for your interest in improving **Cloudict**! Contributions of
all kinds are welcome — bug reports, fixes, features, and especially **new UI translations**.

## Getting started

### Prerequisites
- Windows 10/11, a current Linux distribution or macOS 11+
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- For the offline speech engine, [Rust](https://rustup.rs) (on Linux also `libasound2-dev`)
- Google Chrome, for the Google Translate engine

### Build & run
```bash
# from the repository root
cargo build --release --manifest-path native/cloudict-asr/Cargo.toml   # offline engine
dotnet build src/Cloudict.sln
dotnet run  --project src/Cloudict.App
dotnet test src/Cloudict.Core.Tests
```

Packages for every system are built by the [release workflow](.github/workflows/release.yml).

## Project layout
See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for a full map. In short:
```
src/
├─ Cloudict.Core/       application logic — no UI framework, no OS calls
├─ Cloudict.Platform/   every OS call, behind interfaces
├─ Cloudict.App/        the Avalonia interface
└─ Cloudict.Core.Tests/ tests for Core
native/cloudict-asr/    the offline speech engine (GPL-3.0-or-later)
packaging/              windows · linux · macos
```

## Adding a new UI language

The UI strings are plain JSON files — adding a language takes three small steps:

1. Copy `src/Cloudict.Core/Localization/Strings/Strings.en.json` to `Strings.<code>.json`
   (for example `Strings.de.json`) and translate every value. **Keep the keys unchanged.**
   Add it as an `EmbeddedResource` in `src/Cloudict.Core/Cloudict.Core.csproj`, like the others.
2. Register the code in `src/Cloudict.Core/Localization/LocalizationManager.cs`:
   `SupportedLanguages` (and `RightToLeftLanguages` for a right-to-left script).
3. Add it to the interface-language list in `src/Cloudict.App/Views/SettingsWindow.axaml.cs`.

English (`en`) is the default and fallback language: any key missing from a translation
automatically falls back to its English text.

## Coding guidelines
- Match the style of the surrounding code.
- Keep user-facing strings in the string files (use `{loc:Tr Key}` in XAML and `Loc.Get("Key")`
  in code) — don't hard-code UI text.
- Builds must be free of warnings and errors (CI builds with warnings treated as errors), and the
  tests must pass.

## Licenses
Cloudict is MIT. The code in `native/cloudict-asr/` is GPL-3.0-or-later, as the engine it uses
(tinyasr) is; contributions there are accepted under that license.
