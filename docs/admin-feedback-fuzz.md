# The fuzz pass after a release

After a `/release` that deployed (docs/admin-feedback-check.md, "A release at his word"), the next
pass that may start a session starts this one instead of a fix session. It uses the released
commit like a learner would, screen by screen, and writes down what is broken. It changes no code
and opens no pull request: the runner files each finding as an issue, and the fix stage takes them
like any other (docs/quality-gates.md, step 5). `FEEDBACK_FUZZ=off` in the job's environment turns
it off.

## What you are given

- A worktree at the released commit (`origin/main`), read-only for you: change nothing in it.
- The same session stack and simulator as a fix session (docs/admin-feedback-fix.md, "Running the
  app"): `scripts/session-stack.sh up`, `scripts/session-sim.sh up`, Ailoha with
  `AILOHA_AGENT_PORT=<port>`, `scripts/session-sim.sh screenshot <file>`. The same limits apply:
  only your own stack and simulator, never the Captain's.
- `docs/feature-map.md`: every destination, activity and automation ID. Cover it.
- The test account `e2e@test.local` (docs/local-dev-test-accounts.md). It starts empty: add a
  resource and some words through the app first, so the activities have something to show. Sam
  and other AI features, and voice, do not work on this stack; do not report them.

## What to do

1. Bring up the stack and the simulator; sign in.
2. Go through every native destination and every activity in the feature map: open it, use its
   main path once (start, answer right and wrong, finish), go back, and try its empty and error
   states where you can reach them (no words, a cancelled sheet, a rotated iPad).
3. A finding is something a learner would call broken: a crash or a freeze, an error notice
   without a cause, a button that does nothing, a screen that does not load, text that is cut
   off, overlapping or not localized, a value that is wrong, a state that does not survive going
   back. Not a finding: a wording you would choose differently, a design taste, anything on the
   AI or voice features.
4. For each finding, take a screenshot that shows it into the folder named in your prompt, and
   add an entry to the findings file named there:

   ```json
   {"title": "Quiz: Next does nothing after a wrong answer",
    "where": "VocabularyQuiz",
    "steps": ["Start a quiz from Today's Plan", "Answer the first word wrong", "Tap Next"],
    "expected": "The next word appears",
    "observed": "Nothing happens; the feedback stays on screen",
    "screenshots": ["quiz-next.png"]}
   ```

   The title says what is wrong, where, in one line (the runner skips a title already filed).
   Steps someone else can follow from sign-in. No learner text: only what you typed with the test
   account. At most ten findings; the runner files five a run.
5. `scripts/session-sim.sh down` and `scripts/session-stack.sh down` when you are done.

The findings file is a JSON list; write `[]` when you found nothing. Aim to finish within 25
minutes; the session is stopped at 30. Your final reply's first line is exactly
`RESULT: fuzzed <number of findings>` or `RESULT: failed`, then a short summary of what you
covered and what you could not reach.
