# Other Activity E2E Tests

## 1. Conversation (`/conversation`)

**Prereqs:** None (AI-driven)  
**URL:** `/conversation?resourceId=<id>&skillId=<id>`  
**Services:** ConversationService (AI chat via API), optional ElevenLabs TTS

| Step | Action | Verify |
|------|--------|--------|
| 1 | Navigate to conversation URL | Chat interface loads |
| 2 | Type a message, press send | AI response appears (10–30s) |
| 3 | Continue conversation | Context maintained across turns |

**Pitfall:** Requires working AI gateway chain.

### Native iOS composer and voice mode (2026-11-06)

Gate record: `docs/conversation-voice-learning-value-gate.md`. Voice needs the API's
`/api/v1/realtime/client-secret` and the `gpt-realtime` / `gpt-4o-transcribe` deployments; the
waveform only shows when the app has an API origin.

| Step | Action | Verify |
|------|--------|--------|
| 1 | Open Conversation | No Scenario row above the chat; the toolbar has the masks (scenario) and translate (language) menus |
| 2 | Open the masks menu, pick another scenario | Checkmark on the current one; the chat restarts with the new persona's opening line |
| 3 | Look at the composer | Round quick-phrases button, then a capsule field with a waveform button inside; no Send button, no card |
| 4 | Type a message, press Return | The message is sent, the reply arrives (the keyboard closes) |
| 5 | Tap the quick-phrases button | The eight Korean phrases open above the composer; tapping one fills the field |
| 6 | Tap the waveform (grant the microphone) | Voice panel replaces the composer: Connecting, then "{persona} is speaking"; the partner reads its opening line aloud and no new bubble appears (the app log shows "Realtime voice is reading the partner's last message aloud"). Its later spoken turns appear with a microphone marker and no Listen |
| 7 | When the partner stops | Status "Listening. Speak when you are ready." and the level bar moves while speaking |
| 8 | Speak a target-language sentence (phone only) | A learner bubble shows "Transcribing…", then the transcript; the partner answers aloud |
| 9 | Ask what a word means (phone only) | The partner's turn shows "Checked your vocabulary: word → target = native" (or "word is not in your list") |
| 10 | Tap End voice | Composer returns; spoken turns stay in the chat; typing continues the same thread |
| 11 | Deny the microphone (Settings), tap the waveform | Notice "Voice mode needs microphone access."; text chat unchanged |
| 12 | Start voice, tap Back | Returns to the dashboard; the app log shows "Voice audio stopped" |
| 13 | During voice, open the sliders menu | Two titled groups, "Speaking speed" (100%, 90%, 80%, 70%) and "Pause before reply" (0.5 s, 1 s, 1.5 s, 2.5 s), with the current choices checked; VoiceOver reads "Voice pace, 100%, 0.5 s" |
| 14 | Pick 80%, then 1.5 s | The checkmarks move; the app log shows "Realtime voice pace: speed 0.8, pause 500 ms", then "speed 0.8, pause 1500 ms"; on a phone the partner's next turn is slower and it waits longer after you stop speaking |
| 15 | End voice, quit the app, reopen Conversation, start voice | The session opens with the saved pace ("speed 0.8, pause 1500 ms"); another account on the device has its own pace |

**Pitfalls:** granting a simulator permission terminates the app (relaunch). The simulator's
microphone is the Mac's default input and can be silent, so steps 8-9 need a phone. iPhone Duo
simulators cannot be screenshotted; use an iPhone 18 Pro (iOS 27.0).

### Saved conversations and Earlier conversations (every client)

Gate record: `docs/conversation-history-learning-value-gate.md`. Sign in as `e2e@test.local`.
IDs: web `conversation-history-open`, `conversation-history`, rows `conversation-history-{id}`
(`-open`, `-delete`, `-delete-confirm`); native `native.conversation.history`, rows
`native.conversation.history.item.{id}`, `native.conversation.history.delete.{id}`, then
`native.conversation.history.delete-confirm`.

| Step | Action | Verify |
|------|--------|--------|
| 1 | Open Conversation, leave without typing | Earlier conversations (clock button) lists nothing new: a visit with nothing said is not saved |
| 2 | Send a message, wait for the reply | `Conversation` and `ConversationChunk` rows for the learner (opening line, message, reply); the message's `Comprehension` is filled after the reply |
| 3 | Quit the app (or reload the page), open Conversation, tap the clock | The sheet lists the conversation in the chat's language: scenario name, local time, "3 messages", the reply as preview |
| 4 | Tap it | The chat shows the three messages; sending another adds to the same conversation (no second `Conversation` row) |
| 5 | Switch the chat language, open the clock | Only that language's conversations |
| 6 | Delete a conversation (web: trash then Delete; iOS: swipe, Delete, confirm; Android: trash, confirm) | It leaves the list and the database; deleting the open one starts a new chat |
| 7 | Stop the API mid-reply (web) | The message returns to the input box and its saved row is removed |
| 8 | Make the save fail (device: read-only database) | A banner/toast says the conversation could not be saved; the chat stays; the next message saves both |
| 9 | Sync two devices | A conversation from one is listed and continued on the other; a delete on one removes it from both and the server |

## 2. Reading (`/reading`)

**Prereqs:** Resource with sentences  
**URL:** `/reading?resourceId=<id>&skillId=<id>`  
**Services:** ElevenLabsSpeechService (optional audio)

| Step | Action | Verify |
|------|--------|--------|
| 1 | Navigate to reading URL | Sentences displayed |
| 2 | Toggle translation | Translation shows/hides |
| 3 | Click audio (if available) | Sentence audio plays |

### 2.1 Native iOS Reading (lines, word panel, player)

**Prereqs:** a session stack with `scripts/session-stack.sh seed reading` (a dialogue, "A camera
under the chair", and a prose text), signed in as `e2e@test.local`, the resource chosen under Self
study. A session stack has no speech service: copy a `timestamped_<resourceId>_jiyoung_1.0.mp3`
and `.json` pair into the app container's `Documents` for the audio rows.
**Reach it:** Self study, Reading tile (`native.study.tile.reading`).
**Language roles:** the passage is always in the target language and is always on screen. The
meaning of a word and a line's translation are in the learner's language and appear only when
asked for, beside or under the target text, never in its place.

| Case | Action | Verify |
|------|--------|--------|
| RD-01 | Open the dialogue | The title and its line and word counts first in the text, scrolling away with it; section labels, each speaker's name in its own column; no translation shown; the player at the bottom with the text scrolling behind it, the last line reachable above it; scrolling on by hand leaves only play/pause at the leading edge, scrolling back (or reaching the top) brings the whole player back |
| RD-02 | Open the prose text | Paragraphs with a play mark each; a quote-only paragraph is indented |
| RD-03 | Tap play (`native.reading.play`) | The line being spoken is marked, the text scrolls to it, the count (`native.reading.progress`) follows |
| RD-04 | Tap a speaker's name (`native.reading.block.<n>.label`) | Playback starts at that line |
| RD-05 | Choose Line by line, play | Playback pauses after the line; Play goes on to the next, Previous says it again |
| RD-06 | Change the speed | The audio's rate changes; the value is kept for the next visit |
| RD-07 | Tap a word of this resource (dotted underline) | Panel: the word, its meaning, the sentence it is in, Hear it, the word's stage |
| RD-08 | Tap a word that is not the learner's | Panel offers Remember this word; after it the word shows its stage |
| RD-09 | Tap EN on a line, then EN in the toolbar | That line's translation appears under it; the header shows or hides all; kept for the visit |
| RD-10 | Window 700 points or wider (iPad, an opened foldable iPhone on its side) | The panel is beside the text and never covers it, the text with about 60% of the width on a phone; with no word chosen it shows a hint; one page colour behind header, text, player and panel |
| RD-11 | Narrower window (iPhone, upright or on its side; a foldable's outer display; an opened foldable held upright) | Full-page reading; the panel is a sheet as tall as its content; the chosen word stays in view above it; a word behind the sheet can be tapped |
| RD-12 | Smaller and larger text (toolbar) | 14 to 40 in steps of 2; kept for the next visit |
| RD-13 | Open a text whose audio is still being made | "Preparing audio. You can read while it finishes." in the player; the text can be read and words tapped |
| RD-15 | Study on an opened foldable iPhone, then partly fold it | The page splits in two equal halves: the header and focus cards, and Activities; flat or closed again, one page |
| RD-14 | Dark theme, Korean interface, largest text size | Each of the above still readable; every control at least 44 points |

## 3. Scene Description (`/scene`)

**Prereqs:** Resource with scene images (optional)  
**URL:** `/scene?resourceId=<id>`  
**Services:** SceneService (AI), ElevenLabsSpeechService

| Step | Action | Verify |
|------|--------|--------|
| 1 | Navigate to scene URL | The whole picture, "Your pictures", "Another picture", "Write a sentence" |
| 2 | Write a sentence, "Look closer", back | What was typed stays |
| 3 | Check a sentence with a mistake | "One thing to change", the picture still there |
| 4 | Check a right sentence that is not true of the picture (the image needs a description) | "Look at the picture again", "In the picture" with the difference marked |
| 5 | "Another picture", or another one in the gallery | The finish with every sentence first, then the next picture |
| 6 | Tall, wide and square pictures, one that fails | Never cropped; a message, and the way to another picture |

## 4. Video Watching (`/video-watching`)

**Prereqs:** Resource with YouTube video URL  
**URL:** `/video-watching?resourceId=<id>`  
**Services:** None (embedded YouTube player)

| Step | Action | Verify |
|------|--------|--------|
| 1 | Navigate to video URL | Embedded player loads |
| 2 | Play video | Video plays; transcript visible if available |
