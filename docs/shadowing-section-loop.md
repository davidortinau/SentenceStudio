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
3. Phase 2, word timings: built for iOS on this branch (commit 564834ba); the API change needs a
   production deploy (done 2026-12-27, `api--0000060`). Android follows below; the Razor page is left.

## Where it lives

| Part | File |
| --- | --- |
| Rules shared by every client (A/B placement, clamping, the 0.3 s minimum, taps, where Play starts, pause steps, played and in-section bars) | `src/SentenceStudio.Shared/Services/ShadowingSectionRules.cs` |
| State, commands, end of range, the repeat wait | `src/SentenceStudio.Native/Activities/Shadowing/NativeShadowingPresenter.cs` |
| Player range end (`SetRangeEnd`, `RangeEnded`), bar measurement (`INativeClipWaveform`, the shared NAudio/NLayer `AudioAnalyzer`) | `src/SentenceStudio.Native/Activities/Shadowing/NativeShadowingAudio.cs` |
| iOS player: 10 ms watch, 15 ms fade, pause at B | `src/SentenceStudio.Native.iOS/Platform/NativeShadowingPlayer.cs` |
| Android player: 10 ms watch, pause at B | `src/SentenceStudio.Native.Android/AndroidShadowingPlayer.cs` |
| iOS waveform with markers, the control row | `src/SentenceStudio.Native.iOS/Controls/AppContainers.cs` (`AppWaveform`, `AppWaveformLayout`), `src/SentenceStudio.Native.iOS/Views/Activities/ShadowingComponent.cs` (`ShadowingTimesLayout`) |
| Drag gesture for the markers | SwiftUI library `Gesture(onChanged, onEnded, minimumDistance, coordinateSpace)` (SwiftUI `DragGesture`), local package `0.2.1-local.20261227.1`, library branch `drag-gesture`. The markers drag in `Global` space: a marker moves with the drag, so in its own space the translation shrinks and it jitters. |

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
  Each marker drag keeps its own origin (`ShadowingMarkerDrag`); the bridge's drag gesture
  reports the end of a cancelled drag too. Seeks stay inside the section. Markers drag in global coordinates.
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

## Phase 2 (word timings), iOS

| Part | File |
| --- | --- |
| API: `Text` on `SynthesizeTimestampedRequest` (exactly one of `ResourceId` and `Text`), /synthesize's model and the request's settings, 1,000-character cap, clip cache under the timestamped variant | `src/SentenceStudio.Api/Program.cs`, `src/SentenceStudio.Api/Speech/SpeechClipSpec.cs` (`ForTimestampedPhrase`, `MaxPhraseChars`), `src/SentenceStudio.Contracts/Speech/SynthesizeTimestampedRequest.cs` |
| Device: the timed call (30 s wait), the timings file `<clip>.timings.json` (source-generated JSON, not synced), re-timing an old clip in place, the untimed fallback | `src/SentenceStudio.Native/Adapters/NativeQuizSpeechSource.cs` (`SynthesizeTimedAsync`), `src/SentenceStudio.Native/Activities/Shadowing/NativeShadowingAudio.cs` (`GetTimedAsync`) |
| Words, word seek, word sections, snapping, screen-reader steps by word, the spoken word | `ShadowingSectionRules` (`Words`, `TimingsMatch`, `WordSeek`, `WordSection`, `Snap`, `StepToWord`, `SpokenWord`) |
| Presenter | `TapWordAsync`; `SetSectionStartAsync`/`SetSectionEndAsync` snap |
| iOS | the sentence as plain word buttons in `AppFlowLayout` (`native.shadowing.word.<n>`): underlined in the section, tertiary tone outside it, accent while spoken |

The spoken word stays lit through the pause before the next word: ElevenLabs leaves 80 to 160 ms
between words, and a highlight that went out in each gap blinked.

What ran (2026-12-26):

- API tests (`FullyQualifiedName~Speech`): 134 passed, 9 skipped (Azurite). The new ones cover
  the phrase path, auth, one-of-two, the cap, provider failure.
- Native tests (`Shadowing|ClipWaveform`): 69 passed.
- Code review (medium): five findings, all fixed:
  - Word taps took touches only on the glyphs (content shape added).
  - A timed call that timed out reported offline instead of falling back.
  - Timings that do not spell the sentence were cached and never gave words.
  - A word tap set B before seeking to A.
  - Moving B during the 15 ms fade left the audio silent.
- Session stack with the real speech provider (ElevenLabs eleven_v3 returns character timings)
  and the real AI, iOS simulator through Ailoha:
  - A transcript sentence came as 10 words over 5.4 s.
  - A word tap moved the playhead to 50 ms before the word.
  - With Section on, "다시" then "것이" selected "다시 시작하는 것이" (underlined, the rest dimmed),
    and Play stopped at B.
  - The spoken word took the accent color.
  - A touch at a word's corner, off its strokes, landed.

Review of PR 922 (2026-12-27), fixed:

- The phrase and resource log lines no longer name the caller; a test captures the logs.
- A timed call that runs out of time (30 s) no longer marks the server unreachable: the plain
  clip plays, and the next 45 s of sentences skip the timing. Tested through the real
  `NativeQuizSpeechSource`.
- Play (or Slow/Normal) after an audio failure reaches the server at once instead of repeating
  the remembered failure for 45 s (`TryServerAgain`). Found on the Android emulator.
- A marker held still for 250 ms jumped when the drag went on. The bridge now reports a
  cancelled drag's end, so the time guess is gone.

What ran on the session stack with real speech: iOS simulator, steps N8 to N20, the
markers' accessibility adjust, a clip under 0.6 s, timings that do not spell the sentence, and a
seek or marker move during the wait (a seek plays on, a marker move stops); Android emulator, play, completion, seek, speed, cache, failure, retry, Back; both in English and Korean.
With the server silent an uncached sentence takes 40 s (30 timed, 10 plain) to say so.

## Android (Compose)

The same presenter, rules and automation IDs as iOS (`AndroidSliceShell.Shadowing.Compose.cs`).
What both heads say and how a marker steps moved to `NativeShadowingControls`; marker moves go
through `NativeShadowingMarkerMoves` on both.

- The sentence is a `FlowRow` of words, centered as a block, laid out the same with and without
  timings, so nothing moves when the clip arrives. It now wraps between words.
- The bars are the clip's own (the shared decoder), in the tertiary text color.
- Section, Loop and the pause chip sit on their own row under the times and wrap. The footer
  wraps too: at large text sizes Next was cut off.
- The tiles are Material buttons (`ShadowingTile`), so a control that cannot be used, such as Section
  on a clip under 0.6 s, is a disabled button to TalkBack and not only a faded one.
- Each marker has a 48 dp area; two close markers' areas meet halfway (`MarkerArea`). They drag
  sideways only, so a vertical swipe on one scrolls the page.

What ran (2026-12-27), session stack with real speech, Android emulator:

- Debug: steps N8 to N20, a held drag, a vertical swipe on a marker (landscape), light theme,
  text at 1.8 and 2.0, Korean, a clip without timings.
- The markers' adjust through Android's own `ACTION_SET_PROGRESS` (what TalkBack sends), by a
  shell tool; TalkBack itself was not run.
- Release with R8, in a throwaway worktree that allowed HTTP to the stack: word taps, section,
  marker drag, loop, play, adjust.
- iOS again after the shared move: words, drags, adjust, limits, loop.

Release found a crash that was on `main` already: R8 removed `FontWeight.Normal`, which the Study
board draws, so a Release build closed right after sign-in. The keep rule is added, and
`EveryComposeCompanionValueTheHeadUsesHasAKeepRule` fails for the next one.

## Not done yet

- The Razor page (web and MAUI): sections, loop, word taps.
- The library change (`drag-gesture`) is a local package; it is not pushed or merged upstream.
