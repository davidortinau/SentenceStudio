# Shadowing: section practice and loop

The plan, with the Captain's decisions of 2026-12-26, is the Claude Doc
"Shadowing section practice and loop: build plan"
(https://claude.ai/artifact/8aT1K47DZ4vpfxjYCXoBbj). This note records what was built, where,
and what is left.

## Order

1. Phase 1 on the native iOS app (this branch): Section, Loop, the pause between repeats, the
   speed change that keeps position, the clip's own waveform bars. The Captain checks it on
   Duotopia.
2. Phase 1 on the Android head and the shared Razor page (web and MAUI).
3. Phase 2, word timings, on every client: needs the API change below and a production deploy.

## Where it lives

| Part | File |
| --- | --- |
| Rules shared by every client (A/B placement, clamping, the 0.3 s minimum, taps, where Play starts, pause steps, played and in-section bars) | `src/SentenceStudio.Shared/Services/ShadowingSectionRules.cs` |
| State, commands, end of range, the repeat wait | `src/SentenceStudio.Native/Activities/Shadowing/NativeShadowingPresenter.cs` |
| Player range end (`SetRangeEnd`, `RangeEnded`), bar measurement (`INativeClipWaveform`, the shared NAudio/NLayer `AudioAnalyzer`) | `src/SentenceStudio.Native/Activities/Shadowing/NativeShadowingAudio.cs` |
| iOS player: 10 ms watch, 15 ms fade, pause at B | `src/SentenceStudio.Native.iOS/Platform/NativeShadowingPlayer.cs` |
| Android player: 10 ms watch, pause at B | `src/SentenceStudio.Native.Android/AndroidShadowingPlayer.cs` |
| iOS waveform with markers, the control row | `src/SentenceStudio.Native.iOS/Controls/AppContainers.cs` (`AppWaveform`, `AppWaveformLayout`), `src/SentenceStudio.Native.iOS/Views/Activities/ShadowingComponent.cs` (`ShadowingTimesLayout`) |
| Drag gesture for the markers | SwiftUI library `Gesture(onChanged, onEnded, minimumDistance, coordinateSpace)` (SwiftUI `DragGesture`), local package `0.2.1-local.20261226.2`, library branch `drag-gesture`. The markers drag in `Global` space: a marker moves with the drag, so in its own space the translation shrinks and it jitters. |

The presenter's 100 ms tick used to read any stopped player as the clip's end and move the
playhead to 1. With a section the player pauses at B, so the end now comes from the player's
`RangeEnded`, and a stop anywhere else (an audio interruption) leaves the playhead where it
stopped (`APlayerThatIgnoresTheRangeIsStoppedAtBAndThePlayheadStaysThere`,
`AnInterruptionMidClip_PausesThereWithoutARepeat`).

## Decisions (Captain, 2026-12-26)

- Slow and Normal keep the position, section and play state on every client.
- Loop and its pause carry across sentences in a session; they reset when the activity opens. No
  saved preference.
- Clips cached before Phase 2 are synthesized again on first use, so audio and timings match.
- `Shadowing.razor` gets the feature (parity; MAUI gets features through it).

## Learning Value Gate

**Objective:** the learner hears a part of a target-language sentence again and again and says
it with the audio, then joins the parts until they can say the whole sentence: recall of the
spoken form while the written form stays on screen.

| Section | Loop | Prompt text | Prompt audio | Learner action | Verdict |
| --- | --- | --- | --- | --- | --- |
| off (default) | off (default) | whole target sentence | whole target clip once | comprehension, repetition | ship (today's behavior) |
| off | on | whole target sentence | whole target clip, repeated | repetition until fluent | ship |
| on | off | whole target sentence; outside A..B dimmed, readable | A to B once | repetition of the part | ship |
| on | on | whole target sentence; outside A..B dimmed, readable | A to B repeated | repetition of the part until fluent | ship |
| any | any | target sentence | none (offline or failed; controls hidden with the waveform) | reading | ship (as today) |

- **Empty state and defaults:** a learner opening Shadowing lands on Section off, Loop off, the
  pause 1 s: today's row. No preference is stored.
- **No hidden target:** no state hides the target sentence; dimming keeps it readable. The
  translation toggle is unchanged.
- **Answer leakage:** nothing is graded; no prompt-side asset changes.
- **Acceptance:** `.claude/skills/e2e-testing/references/listening-activities.md`, native steps
  N4 and N8 to N17.

## What ran (2026-12-26, iOS step)

- `dotnet test tests/SentenceStudio.Native.Tests --filter "Shadowing|ClipWaveform"`: 49 passed,
  0 failed. Includes a real MP3 (`tests/fixtures/audio/speech-gap-speech.mp3`, two phrases and
  a 0.9 s gap) through `NativeClipWaveform`: the gap draws low, the words high.
- Code review (medium) on the diff: five findings, all fixed. A late end event from an earlier
  pass is ignored (pass counter). Android waits for `SeekComplete` before it checks the range.
  Each marker drag keeps its own origin, and a drag SwiftUI cancelled without an end starts
  fresh after 250 ms. Seeks stay inside the section. Markers drag in global coordinates.
- iOS simulator (iPad, session stack, `e2e@test.local`, reading sample, Mac Yuna clips placed
  in the device cache), driven through Ailoha:
  - The bars are the clip's own.
  - Section puts A at the playhead and B at the end.
  - Dragging A and B follows the finger, and the bars outside the section dim.
  - Play with Section on plays A to B once, stops at B, and the next Play starts at A.
  - Loop repeats after the pause, with Pause showing during the wait; a Pause in the wait cancels it.
  - The chip cycles 1.5, 2, 0, 0.5, 1 s.
  - Slow while playing keeps the section and play state.
  - Next clears the section and keeps Loop and its pause.
  - Korean labels and VoiceOver values are correct.
  - Fixed on the way: the Loop label was cut to "Lo…" (the controls row is now fixed at its ideal
    size), and the spoken marker time rounded while the button truncated.
- `dotnet build` of the Android head: succeeded (only the player changed there; no UI yet).
- Not checked on a simulator: an iPhone-width (folded Duo) layout, where the controls wrap
  under the times. The Captain checks it on Duotopia.

## Not done yet

- Android Compose screen and the Razor page (step 2).
- Phase 2 (word timings): a `Text` alternative on `SynthesizeTimestampedRequest`, timings stored
  with the clip, tappable words, marker snapping. It needs a production API deploy.
- The library change (`drag-gesture`) is a local package; it is not pushed or merged upstream.
