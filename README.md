# StarWhale DeskPet

StarWhale DeskPet is an AI-ready native Windows desktop companion built with .NET 10, SkiaSharp, WinForms, and Win32. Whale and Astra sit quietly on your desktop, follow your pointer, and tap along on their own little keyboard as you work. Run either character on its own or launch both.

![Whale and Astra rendered by StarWhale DeskPet, shown with the English settings window](docs/desktop-preview.png)

## What works today

- **Pixel-accurate transparency.** SkiaSharp renders premultiplied BGRA frames for Win32 `UpdateLayeredWindow`. A separate no-activate hit window provides drag, click, and click-through behavior without stealing keyboard focus.
- **Local input reactions.** `WM_INPUT` maps keyboard and mouse activity to a compact 63-key animation. Input pulses stay in memory and the app stores no typed text. Privacy pause disables input reactions and clears queued pulses.
- **Live2D-style local deformation.** Separate soft meshes animate ears and tails with spring motion while protecting the face, eye direction, and head accessories. This is native mesh animation using SkiaSharp.
- **Two characters, two processes.** Whale and Astra have independent tray icons, settings, and single-instance locks. `--both` launches both with separate stage positions.
- **Animated actions and focus tools.** Double-click a pet or use its English settings panel to play a transparent WebP action. Automatic playback waits for a pause in typing, and keyboard activity can fade a running clip out. Focus timers, water reminders, reduced motion, and click-through are included.

This edition ships with four compact sample clips, two for each character. Additional compatible WebP clips can be added without rebuilding the animation engine.

## Build and run

Use an interactive 64-bit Windows session with the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet test --nologo -warnaserror
dotnet run --project src/StarWhaleDeskPet -- --both
```

Use `--whale` or `--astra` to launch one character. Drag a pet to move it, double-click to play an action, and right-click for settings, privacy pause, click-through, or exit.

To build a standalone Windows package locally:

```powershell
dotnet publish src/StarWhaleDeskPet -c Release -r win-x64 --self-contained true -o publish
.\publish\StarWhaleDeskPet.exe --both
```

For custom clips, place transparent animated WebPs in `src/StarWhaleDeskPet/Assets/whale/actions/` or `src/StarWhaleDeskPet/Assets/astra/actions/` before building. In a built copy, use the matching folders under `Assets/` beside the executable. Name each file with a distinct action ID such as `sip_tea.webp`.

## Architecture

| Area | Responsibility |
| --- | --- |
| `Native` | Win32 messages, `WM_INPUT`, monitor and DPI handling, transparent presentation, and native hit regions |
| `Core` | Input aggregation, character state, motion springs, action scheduling, and companion timers |
| `Rendering` | SkiaSharp composition, local meshes, gaze, keyboard animation, and bounded WebP decoding |
| `App` | WinForms settings, tray controls, privacy state, and process coordination |
| `tests` | 238 automated tests covering scheduling, rendering, input, interaction, and multi-process launch behavior |

## Grok integration roadmap

The current application is local-only and does not call a hosted model. The planned integration would be opt-in:

1. **Low-latency conversation.** Use the Grok API for short streamed conversations. Map the assistant's response to a constrained mood and animation state the desktop client can render.
2. **Coding companion.** Use only context the user explicitly shares, such as a selected snippet or a one-off screen capture, to provide coding explanations and focus reminders. Screen capture and model access would be off by default.
3. **Function calling.** Expose a small validated tool interface for actions such as playing a named clip, starting a focus timer, or setting a reminder. The client would validate arguments and require confirmation for actions with external effects.

Real interactive usage would include text input and output tokens for repeated sessions, vision tokens for optional shared images, and structured tool calls for action dispatch. Development needs API access to measure time to first token, context cost, and tool-call reliability before releasing the integration.

## License

Released under the [MIT License](LICENSE).
