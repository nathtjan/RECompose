# Third-party notices

| Component | Used for | Licence |
|---|---|---|
| [JUCE](https://github.com/juce-framework/JUCE) 9 | audio devices, file decoding (engine) | AGPLv3 (JUCE's open-source option) |
| [r8brain-free-src](https://github.com/avaneev/r8brain-free-src) 6.5 | sample-rate conversion (engine) | MIT |
| [Signalsmith Stretch](https://github.com/Signalsmith-Audio/signalsmith-stretch) 1.4.0 with [Signalsmith Linear](https://github.com/Signalsmith-Audio/linear) 0.6.4 | live key and tempo (engine) | MIT |
| [LAME](https://lame.sourceforge.io/) 3.100 (the libmp3lame encoder) | MP3 files from Render audio (engine) | LGPL 2 or later; the engine's full source is published under the AGPL, so it can be relinked with another LAME |
| [Steinberg ASIO SDK](https://www.steinberg.net/developers/) 2.3.4 | ASIO on Windows (engine) | GPLv3 (the SDK's open-source option) |
| [whisper.cpp](https://github.com/ggml-org/whisper.cpp) 1.9.5 with ggml | offline guide transcription (engine) | MIT |
| Whisper `ggml-base.en` model (OpenAI Whisper weights converted by whisper.cpp) | speech model, shipped in `models/` | MIT |
| AudioToolbox (macOS), Media Foundation (Windows) | AAC files from Render audio (engine) | part of the operating system, not shipped |
| [Avalonia](https://github.com/AvaloniaUI/Avalonia) | desktop UI | MIT |
| [Anthropic C# SDK](https://github.com/anthropics/anthropic-sdk-csharp) 13.3 with Microsoft.Extensions.AI.Abstractions | the optional assistant | Apache 2.0 (SDK), MIT |
| [Velopack](https://github.com/velopack/velopack) 1.2 with Newtonsoft.Json | installer and updates | MIT |
| [Hanken Grotesk](https://github.com/marcologous/hanken-grotesk) | UI font | SIL Open Font License 1.1, `design/licenses/HankenGrotesk-OFL.txt` |
| [Martian Mono](https://github.com/evilmartians/mono) | font for live numbers | SIL Open Font License 1.1, `design/licenses/MartianMono-OFL.txt` |
| REC Accidentals (subset of DejaVu Sans Bold) | ♭ ♮ ♯ glyphs | Bitstream Vera / DejaVu licence, `design/licenses/RECAccidentals-DejaVu-LICENSE.txt` |
| [xUnit.net](https://github.com/xunit/xunit) | tests only | Apache 2.0 |

Planned additions are listed with their licences in the milestone plans in `docs/milestones/`.
