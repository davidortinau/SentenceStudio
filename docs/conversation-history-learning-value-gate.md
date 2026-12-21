# Learning Value Gate: saved conversations and Earlier conversations

Applies `.squad/skills/learning-value-gate/SKILL.md` to the Captain's decision that conversations
save their history: every client (the shared Razor page for the web and MAUI, the native iOS and
Android heads) saves each message as it is sent and received, lists the learner's earlier
conversations, continues one, and deletes one, through sync.

What changed: the saving, the Earlier conversations list (a clock button beside the language
menu), continuing and deleting. The chat itself (prompts, scenarios, grading, corrections, voice,
quick phrases, the opening line) is unchanged.

## 1. Learning objective

The learner returns to a target-language conversation they had and continues producing
target-language replies in the same context, so a dialogue can build over several visits instead
of starting over each time.

## 2. Language-role matrix

| State | Prompt | Response | L2 exposure | L2 retrieval | Verdict |
|-------|--------|----------|-------------|--------------|---------|
| New chat (unchanged) | partner's target-language opening line | learner types or speaks the target language | yes, the opening line | production | ship |
| Continued chat | the saved target-language messages, partner's last line | learner types or speaks the target language | yes, the whole saved thread | production in context | ship |
| Earlier conversations list | each row: scenario name (native UI language), local time, message count, latest line (in the conversation's language) | tap to continue, or delete | yes, the latest line | none (a navigation list) | ship: a list, not an exercise; tapping leads to the continued-chat row |
| Voice mode (unchanged) | partner speaks the target language | learner speaks | yes | production | ship; its turns are now saved as text, ungraded |

No state is native prompt plus native response: the list only navigates, and every chat state is
the existing target-language chat.

## 3. Learner action

Continued chat: production of a novel utterance in the target language, with the earlier turns as
comprehension input. The list asks for no language action.

## 4. Empty-state and default review

A first-time learner opens Conversation as before (new chat, the persona's opening line). Opening
the page and leaving saves nothing: the conversation row is made with the learner's first
message, the held opening line saved just before it. The list, before anything is said, shows
"No earlier conversations in this language yet. A conversation is saved once you send a message." The list shows only the chat's current language
(the model keeps language histories apart), so switching language never surfaces a thread in
another language. A conversation whose scenario was deleted continues with the default persona.

## 5. Answer-leakage checklist

- [x] Nothing is graded on the list; the comprehension score is saved on the learner's own
  message, as the page already showed it after the reply.
- [x] The preview is the latest message of that conversation, the learner's own or the partner's;
  no translation, correction or answer is shown in the list.
- [x] Accessibility labels name the row (scenario, time, count, preview) and the actions
  ("Continue {name}", "Delete {name}"), not hidden content.
- [x] A message no reply came to is taken back from storage with it (web), so a retry is not
  saved twice; the native heads keep it in the chat, as before, and it stays saved.

## 6. Acceptance cases

`.claude/skills/e2e-testing/references/other-activities.md`, "Saved conversations and Earlier
conversations (every client)". Tests: `tests/SentenceStudio.UnitTests/Services/ConversationTranscriptTests.cs`,
`tests/SentenceStudio.UI.Tests/Activities/ConversationStartAndReplyTests.cs` (History_* and
Save_Fails_*), `tests/SentenceStudio.Native.Tests/NativeConversationHistoryTests.cs`,
`tests/SentenceStudio.Native.Tests/Device/Activities/DeviceActivityPresenterTests.cs`
(Conversation_saves_messages_on_the_device_…), `tests/SentenceStudio.Api.Tests/Data/ConversationStorePostgresTests.cs`,
`tests/SentenceStudio.Sync.Simulation.Tests/ConversationSyncTests.cs`.
