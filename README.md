# Zava Deck Studio

> **Built by Surface AI Factory.** A Microsoft Surface engineering prototype for Zava.

Zava Deck Studio builds PowerPoint decks **offline, with Local AI only**. Give it a topic, a prompt and a
design template; a small language model running on this PC writes every slide and its speaker notes, and
the app assembles a real `.pptx` from the template's own slide masters and layouts. Nothing is sent to the
cloud.

## What you see

- **Header:** where inference is running (for example `GPU · WebGPU` and the chip name), the model, tokens
  written and the live speed, GPU/NPU utilisation, and a cloud chip showing **0 bytes sent**.
- **01 What is the deck about:** topic, prompt (up to 1,500 characters) and four sample briefs (`Ctrl+1` to `Ctrl+4`).
- **02 Design template:** four Zava templates, plus your own (see below).
- **03 Shape the deck:** length (5 to 15 slides), audience (External or Internal), on-slide detail
  (Light, Balanced, Detailed), speaker notes (Talking points or Full script) and an optional
  "How this deck was built with Local AI" appendix slide.
- **While it builds:** percentage and time left, what the model is doing right now, a live preview of the
  slide being written in the template's colours and fonts, its speaker notes, and a step-by-step feed with
  tokens and speed for every on-device call.
- **When it's done:** the slides rendered by PowerPoint from the saved file, build metrics and a plain
  summary of how Local AI built the deck.
- **Ribbon and Details (`Ctrl+I`):** model build, execution provider, hardware, NPU attempt, GPU approval,
  load time, first-token time, session tokens, replay recordings. **About** carries the Zava branding.

## How Local AI is used

1. **Read the template** (app): slide master, layouts, theme colours and fonts.
2. **Plan the storyline** (one model call): deck title, subtitle and a title and key message per slide.
3. **Write every slide** (one model call per content slide): on-slide text and speaker notes. Replies
   that miss the format are re-asked with a precise hint; short notes get a follow-up notes-only call.
4. **Assemble** (app): fills the template's own placeholders, sizes text to fit, adds notes, footers and
   slide numbers.

The model runs in-process through the **Foundry Local SDK** (no web service). Hardware policy:
**NPU first → GPU only after you approve it → labelled replay**. This PC has no NPU that Foundry Local can
use, so the app asks once before using the GPU (tick "Remember my choice" to skip the prompt next time).
On this device `phi-4-mini` runs on the GPU through WebGPU at about 25 to 38 tokens per second; a 10-slide
deck takes under a minute.

## Templates

`Templates\` holds four real Zava templates you can open in PowerPoint: **Midnight**, **Daylight**,
**Horizon** and **Grove**. Each has 13 named layouts and sample slides.

### Upload your own template

Any `.pptx` or `.potx` works. Three ways to add one:

- Click **Upload your template**, or the dashed **Upload your template** tile in the gallery.
- **Drag and drop** one or more files onto the Design template card.
- Pass the file on the command line or use **Open with**: `ZavaDeckStudio.exe "C:\path\Brand.pptx"`.

The app checks the file, keeps a copy in `Templates\My templates\` (your original is never changed) and
shows **how Local AI will fill your layouts**:

| Badge | Meaning |
|---|---|
| **Own layout** | The template has a layout for that slide type (for example Comparison, Section Header, Number Large, Statement, Conclusion) |
| **Placed as text** | A standard content layout is used and the content is written as text (for example three cards as three bold-led points) |
| **Closest fit** | No suitable layout, so the closest title-and-text layout is used |

It then writes a short sample deck with your template and renders it with PowerPoint, so the gallery and
showcase show your template filled with content. Use the **i** button to see the report again and the bin
button to remove an uploaded template.

Files that can't be used are explained: encrypted or sensitivity-labelled files (save an unprotected copy),
old `.ppt` files (save as `.pptx`), macro-enabled files and theme-only `.thmx` files.

## Run it

```powershell
.\tools\Start-Demo.ps1            # builds if needed, then starts the app
```

Or build and run by hand (ARM64 shown):

```powershell
dotnet build src\ZavaDeckStudio\ZavaDeckStudio.csproj -c Release -p:Platform=ARM64
.\src\ZavaDeckStudio\bin\ARM64\Release\net9.0-windows10.0.26100.0\win-arm64\ZavaDeckStudio.exe
```

Decks are saved in `Decks\`. Shortcuts: `F5` or `Ctrl+Enter` build · `Esc` stop · `Ctrl+1..4` samples ·
`Ctrl+O` open the last deck · `Ctrl+R` replay · `Ctrl+I` details · `F11` full screen.

## Before a demo: rehearse

```powershell
ZavaDeckStudio.exe --warmup --allow-gpu                       # all four samples, live
ZavaDeckStudio.exe --warmup --allow-gpu --samples 1,3          # just some of them
ZavaDeckStudio.exe --warmup --allow-gpu --template "Templates\My templates\Brand.pptx"
```

`--allow-gpu` is your explicit approval to use the GPU. The rehearsal loads the model, builds the decks
live into `Decks\Rehearsal`, records them for the replay safety net and writes a GO/NO-GO report to
`%LOCALAPPDATA%\ZavaDeckStudio\warmup.json`.

**Replay safety net:** every successful live build is recorded. If the model can't load, stalls (45 s
first-token watchdog) or you press `Ctrl+R`, the build replays text recorded live on this PC. It is always
labelled **REPLAY** and is never presented as live. Recordings of the four samples ship in
`src\ZavaDeckStudio\Assets\replay.json`.

## Project layout

| Path | Purpose |
|---|---|
| `src\ZavaDeckStudio.Core` | Deck structure, prompts, tolerant reply parser, deck builder with progress estimates, template reader, layout matching and the `.pptx` writer (Open XML SDK) |
| `src\ZavaDeckStudio` | WinUI 3 app: Foundry Local runtime, hardware policy and GPU consent, replay, template library, UI |
| `tools\ZavaDeckStudio.Forge` | Creates the Zava templates and runs offline QA: `templates`, `sample`, `samples`, `validate`, `info`, `preview` |
| `tools\Render-Previews.ps1` | Renders slides to PNG with PowerPoint, read-only |
| `Templates\` | The Zava templates, their previews and `My templates\` for your uploads |

`forge info <template>` prints the layout fit report for any template, and `forge preview <template> <out.pptx>`
fills it with the sample preview slides.

## Disclaimer

This application is a **prototype created for educational and demonstration purposes** by the Microsoft
Surface AI Factory team. Not for production use. No Microsoft support or SLA. AI-generated content may be
inaccurate: review every claim and figure before presenting. Zava and the customers in the samples are
fictitious. All AI inference is performed locally on-device.

*© Microsoft Corporation · Surface AI Factory*
