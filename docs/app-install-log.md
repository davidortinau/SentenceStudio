# App install log

What each of the Captain's phones runs, and since when. One line per install of the native
iOS Release app, oldest first, written by `scripts/ios-phone.sh` once the install has
succeeded. It is the phones' counterpart of `docs/deploy-log.md`: a fault in what the server
answers is dated against the deploy log, a fault in a native screen against this one.

Each line gives:

- the time the install finished, in UTC, by this Mac's clock. Lines written from 2026-11-29
  on have the same moment on the Captain's own clock in brackets after it, as in
  `(7:41 PM CST Nov 29)`: that is for him to read. A report is dated against the UTC time;
- the commit the app was built from, and its subject. `git show <commit>:<path>` reads the
  code that build ran, and `git merge-base --is-ancestor <fix> <commit>` says whether it had a
  fix. The script keeps the commit it built in the checkout's git directory, so the usual
  second run (`--yes --no-build`, after the Captain approves) names it even when the checkout
  has moved since the build;
- the phone, in brackets;
- `commit not checked`, when the script did not build the app it installed (it was built
  another way, or built again since, or the script's own build of a later commit failed and
  left an earlier app in place). The commit on such a line is only that checkout's `HEAD` at
  the install, which the script cannot check against the app: the line says that an install
  happened and when, and nothing about what the build had. Do not conclude from its commit
  that the phone had or lacked a fix. The script also prints a note: whoever knows the commit
  the app was built from corrects the line and takes the words out before committing it;
- `built with uncommitted changes`, when the build took in what no commit holds: a tracked
  change, or an untracked file under `src` that git does not ignore (the rule of
  `scripts/prod-deploy.sh check`). That app is the commit plus something this log cannot
  name, so do not conclude from the commit alone that it had or lacked a fix. On a line that
  is also marked `commit not checked`, it is the state of the checkout at the install, since
  the script did not see the build.

A phone runs a line's commit from its time until that phone's next line.

This is a history of installs, kept by the script that makes them, and not proof of which
build showed a given screen. It knows nothing of an install made another way (Xcode,
`xcrun devicectl` by hand, TestFlight), of the MAUI app, or of any other device, and a line
with no successor only says that this script has not installed on that phone since. A line's
commit may be on a branch that was never pushed: when `git cat-file -e <commit>` fails, the
log cannot say what that build had. Say so when a conclusion rests on it.

The script appends the line and does not commit it: commit and push it with the next push,
because a reader finds it on `main`. Do not reorder or reword the lines; the script adds each
new one at the end of this file. Every install gets a line, the same build installed again
included. An install made another way is added by hand in the same form. If the line cannot
be written, the script says so, leaves this file as it was, prints the line to add by hand
and exits non-zero; the app is installed all the same.

Nothing recorded the installs made before this log: the first line below is the first
install after `scripts/ios-phone.sh` began to write it.

## Installs

- 2026-11-30 01:41 UTC `d9cbf8ddaf323dad42ea75e29339d12dc07a1012` Merge pull request #441 from davidortinau/feedback/issue-433 (phone `Duotopia`)
- 2026-11-30 13:24 UTC (7:24 AM CST Nov 30) `01fc3cb1d393b9fdd627dfcae7eee56a52d4bb28` Row test: a row that paints its own surface is compared by what is on it (issue 397) (#501) (phone `Duotopia`)
- 2026-11-30 16:31 UTC (10:31 AM CST Nov 30) `60ca9b094c71fca3f0f64a16ed5ae1b05905c217` Merge feat/honest-sync: local writes are confirmed in the background; no sync caption on the iOS Study page (phone `Duotopia`)
- 2026-11-30 18:45 UTC (12:45 PM CST Nov 30) `bb719a1e31be99a71fc2ad2bfb4794c46e423019` Merge feat/sam-notices: system notices in Sam on iOS (bell, cards, badges, toast, Sync now) (phone `Duotopia`)
- 2026-12-01 02:37 UTC (8:37 PM CST Nov 30) `1b50b792181f757c2265cb84854db09df75af3c2` Merge fix/study-interrupted-load: iOS app log file, themed message block, Study reloads after an interrupted load (phone `Duotopia`)
- 2026-12-01 03:18 UTC (9:18 PM CST Nov 30) `c69e2d0d233919f897a580f25d6e53c26b9bb0be` Merge fix/vocab-review-no-skill: the Vocabulary Review card carries no skill (issue 529) (phone `Duotopia`)
- 2026-12-01 05:17 UTC (11:17 PM CST Nov 30) `ad424958783e31ebb6d1958860d413efa954288a` Merge fix/quiz-done-pop: a page the app closes waits for the running action (Done on the quiz summary) (phone `Duotopia`)
- 2026-12-02 03:10 UTC (9:10 PM CST Dec 1) `3b819927ef9316901432f4231a0336b489688fc5` Merge pull request #528 from davidortinau/feedback/issue-416 (phone `Duotopia`)
- 2026-12-03 20:52 UTC (2:52 PM CST Dec 3) `e356e707a8e35457591aa7a3189cfd11878e55de` Use source-generated JSON on NativeAOT sign-in, plan facts, and sync resend paths (#700) (phone `Duotopia`)
- 2026-12-10 00:54 UTC (6:54 PM CST Dec 9) `a0c83ebdacb33af5c74fef75d468dea437608810` Move the native iOS app to the Microsoft.SwiftUI Next runtime (#762) (phone `Duotopia`)
- 2026-12-13 04:57 UTC (10:57 PM CST Dec 12) `d44821c1a4e3c952a415ff09b0b9887394e5ff6f` Vocabulary search: a status suggestion is found by the word the learner sees (#740) (phone `Duotopia`)
- 2026-12-14 21:19 UTC (3:19 PM CST Dec 14) `ce93b8c1fcdcda6a2c99b768eb99a7950ac42b9c` Dashboard Quick Start: starter words and resource save together, so a failed save leaves no words behind (#831) (phone `Duotopia`)
- 2026-12-15 16:08 UTC (10:08 AM CST Dec 15) `0796e459cee9adf834c2c7c41d05df003cd8936d` Merge remote-tracking branch 'origin/main' into study-redesign (phone `Duotopia`)
- 2026-12-15 16:38 UTC (10:38 AM CST Dec 15) `7b5a1347d6da120ffb530f62a9ab519dc4ffaac1` Study board: match the design's layout (phone `Duotopia`)
- 2026-12-15 19:25 UTC (1:25 PM CST Dec 15) `799b33009d7dd3aadd3441f4be497ffc8750120d` Deploy log: 4c49013a to production (phone `Duotopia`)
- 2026-12-15 23:31 UTC (5:31 PM CST Dec 15) `aa3e6dc8b37ebac0a204cd5e0833f4833fad44ee` Android Sync now: a timed-out sync ends the Syncing state (phone `Duotopia`)
- 2026-12-17 03:43 UTC (9:43 PM CST Dec 16) `30604a61b71d82cfe8f0c74dd742849721b843f8` Reading: acceptance cases for the native iOS screen (phone `Duotopia`)
- 2026-12-17 04:20 UTC (10:20 PM CST Dec 16) `c4b98a137c2a37522ede5972c6ab317d59261e83` Reading and Study on an opened foldable iPhone: changes from the first look on the phone (phone `Duotopia`)
- 2026-12-17 04:51 UTC (10:51 PM CST Dec 16) `f0e8e7c5d06e79016184dacd0b453c50323e757f` Reading: more room for the text; Study: two halves while a foldable iPhone is partly folded (phone `Duotopia`)
- 2026-12-17 05:14 UTC (11:14 PM CST Dec 16) `f3b04ac54e3d97d5355d5c8cb5993b5209df4540` Reading: EN in the toolbar rail; the player folds to play/pause while scrolling on (phone `Duotopia`)
- 2026-12-17 05:29 UTC (11:29 PM CST Dec 16) `d2e8a783ca8dd8dd78b3da674fde2ea18bebb115` Reading: EN joins the text-size and Sam buttons (phone `Duotopia`)
- 2026-12-17 22:52 UTC (4:52 PM CST Dec 17) `d3fcc987674d8ab4eafb47988c2f9f2a1450c837` Deploy log: cf790986 to production (phone `Duotopia`)
- 2026-12-18 00:20 UTC (6:20 PM CST Dec 17) `a33299787e78189f5bb31c86b59cdab51104455c` Merge the native heads' quiz and voice doc section (phone `Duotopia`)
- 2026-12-18 01:38 UTC (7:38 PM CST Dec 17) `4eeae76ef42ea3fda922ebfad33c384df090c98b` iOS: a study-language switch reaches an open Profile page (phone `Duotopia`)
- 2026-12-19 22:03 UTC (4:03 PM CST Dec 19) `dfcae2be919570cea22cabedac442f4fadec5d09` NativeAOT build on the new device data layer (app code as c35b3a2f; NativeAot=true, NativeDataLayer=Device) (phone `Duotopia`)
- 2026-12-19 22:10 UTC (4:10 PM CST Dec 19) `578ea32416f5970673f072b337e884cb5b2f1351` Device data: read PostgreSQL's -infinity and infinity times; Duotopia's Vocabulary list failed on one (phone `Duotopia`; NativeAOT, device data layer)
- 2026-12-23 00:15 UTC (6:15 PM CST Dec 22) `fdb7c5e198f9837147087cada5d044d049db5063` Guided card: the plan's skill opens its details on the web, iOS and Android (#902) (phone `Duotopia`; NativeAOT; the uncommitted changes were the build scripts only, committed as 46584435)
- 2026-12-23 02:36 UTC (8:36 PM CST Dec 22) `e3432c69c7ead051f2c4dd9756275e61ffc1bde9` Guided card: the skill row opens why this plan; spaced 44-point header icons; phone builds always NativeAOT (phone `Duotopia`; NativeAOT)
- 2026-12-23 04:00 UTC (10:00 PM CST Dec 22) `12626fb3eafba05aeacca0d0213835f389cfda60` Guided card: the skill row opens the skill's details in the card's sheet (phone `Duotopia`)
- 2026-12-26 22:55 UTC (4:55 PM CST Dec 26) `057c5b2b05f530c79dfb5ecbd5b830026e04f79b` Shadowing: section practice and loop on the native iOS app (phone `Duotopia`, NativeAOT)
- 2026-12-28 02:28 UTC (8:28 PM CST Dec 27) `d7327ac1cfd143c599c159cd038947535134da4b` Merge pull request #922 from davidortinau/shadowing-section-loop (phone `Duotopia`)
- 2026-12-31 02:20 UTC (8:20 PM CST Dec 30) `418f70377f054437957b0d45e9211b2b2676ce73` Docs: the graders' new fields and the model check (phone `Duotopia`)
- 2027-01-02 05:28 UTC (11:28 PM CST Jan 1) `fc556dba7ff78a186756a2527a42734a16ca281e` Tests: a seeded learner is from before the start, feedback's learners need no account, and a visitor meets the start at / (phone `Duotopia`)
- 2027-01-02 17:27 UTC (11:27 AM CST Jan 2) `803dda4dbd0e4ea70eeedc54fe48eae2711536f2` iOS: "Listen to both" no longer ends the app when the example finishes (phone `Duotopia`)
