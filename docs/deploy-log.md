# Deploy log

What production ran, and since when. One line per production deploy, oldest first, written by
`scripts/prod-deploy.sh after` when its post-deploy checks pass (so `deploy` writes it too).

Each line gives:

- the time the API's new revision was created, in UTC, as Azure reports it. That revision
  answers from a minute or two after that time, so a turn within a few minutes of it may have
  been answered by either build. Lines written from 2026-11-29 on have the same moment on the
  Captain's own clock in brackets after it, as in `(7:41 PM CST Nov 29)`: that is for him to
  read. A report is dated against the UTC time;
- the commit that was deployed, and its subject. `git show <commit>:<path>` reads the code
  that build ran, and `git merge-base --is-ancestor <fix> <commit>` says whether it had a fix.
  `deploy` keeps the commit it shipped, so the line names it even when `after` is rerun later
  from a checkout that has moved. `after` run where `deploy` did not make the revision (a
  deploy by hand, another checkout) takes that checkout's `HEAD`, which the script cannot
  check against Azure, and prints a note to correct the line if that is not what was deployed;
- the name of the API revision in Azure.

Production runs a line's commit from its time until the next line's time.

This is a history of deploys, kept by the script that makes them, and not proof of which build
answered a given turn: a line's time is a minute or two before its build answers, and a deploy
that has no line (below) leaves a gap that reads as the build before it. Say so when a
conclusion rests on it.

The script appends the line and does not commit it: commit and push it with the next push,
because a reader finds it on `main`. Do not reorder or reword the lines; the script adds each
new one at the end of this file, and skips a revision that is already here. A deploy made
another way (the runbook's steps by hand, or `aspire deploy`) is added by hand in the same form.

Before this log, deploys were written up one by one, and not all of them. Those records are
`docs/release-2026-11-native-platform-heads.md` (2026-11-05, 2026-11-06, 2026-11-12),
`docs/handoff-lilliput.md` (2026-11-14) and `docs/admin-portal-plan.md`, "Deployed"
(2026-11-16). Production was deployed after 2026-11-16 and before the first line below (it
ran the 2026-11-24 fix for issue 258 on 2026-11-25); those deploys are not recorded anywhere
under `docs/`.

A deploy whose post-deploy checks failed has no line until `after` passes: if production
keeps that build meanwhile, the log is behind by that deploy. The same holds when the checks
passed and the line could not be written (this file cannot be written, the disk is full):
`after` says so, leaves this file as it was and exits non-zero, and rerunning it adds the line.

## Deploys

- 2026-11-28 04:54 UTC `f4b6621ceace0a6591605481ca8d256805206f76` Merge pull request #366 from davidortinau/feedback/issue-333 (API revision `api--0000049`)
- 2026-11-29 03:28 UTC `57d60e61bb06eeb61382fea19448f8c1c2478e47` Merge pull request #386 from davidortinau/feedback/issue-352 (API revision `api--0000050`)
- 2026-11-30 05:46 UTC (11:46 PM CST Nov 29) `01fc3cb1d393b9fdd627dfcae7eee56a52d4bb28` Row test: a row that paints its own surface is compared by what is on it (issue 397) (#501) (API revision `api--0000051`)
- 2026-12-02 03:07 UTC (9:07 PM CST Dec 1) `3b819927ef9316901432f4231a0336b489688fc5` Merge pull request #528 from davidortinau/feedback/issue-416 (API revision `api--0000052`)
- 2026-12-03 20:50 UTC (2:50 PM CST Dec 3) `e356e707a8e35457591aa7a3189cfd11878e55de` Use source-generated JSON on NativeAOT sign-in, plan facts, and sync resend paths (#700) (API revision `api--0000053`)
- 2026-12-14 21:11 UTC (3:11 PM CST Dec 14) `ce93b8c1fcdcda6a2c99b768eb99a7950ac42b9c` Dashboard Quick Start: starter words and resource save together, so a failed save leaves no words behind (#831) (API revision `api--0000054`)
- 2026-12-15 19:18 UTC (1:18 PM CST Dec 15) `4c49013aa6be8c1e9cd4c0d9abbd7f4cb86d3e8a` Merge pull request #839 from davidortinau/study-redesign (API revision `api--0000055`)
- 2026-12-17 22:43 UTC (4:43 PM CST Dec 17) `cf7909862473381e3eef77c4f3d208fed02c3c52` Native Settings: the picker's first segment reads "All" (API revision `api--0000056`)
- 2026-12-19 21:54 UTC (3:54 PM CST Dec 19) `c35b3a2f47c448f561e5c2eb7694510846d64642` Sync deletes use the existing deletion log; the duplicate tombstone table is gone (API revision `api--0000057`)
- 2026-12-20 21:49 UTC (3:49 PM CST Dec 20) `0429180ac6298d4f7c58a3f53f1c0164dd157e05` Conversations kept before sync reach the server; scene photo IDs in one form (API revision `api--0000058`)
- 2026-12-21 14:57 UTC (8:57 AM CST Dec 21) `ee79404df286dda0d3a73f9a0ddfc2b082045018` Merge remote-tracking branch 'origin/main' into prod-diagnostics-proposal (API revision `api--0000059`)
- 2026-12-28 02:24 UTC (8:24 PM CST Dec 27) `d7327ac1cfd143c599c159cd038947535134da4b` Merge pull request #922 from davidortinau/shadowing-section-loop (API revision `api--0000060`)
- 2026-12-31 02:07 UTC (8:07 PM CST Dec 30) `418f70377f054437957b0d45e9211b2b2676ce73` Docs: the graders' new fields and the model check (API revision `api--0000061`)
- 2027-01-02 05:23 UTC (11:23 PM CST Jan 1) `fc556dba7ff78a186756a2527a42734a16ca281e` Tests: a seeded learner is from before the start, feedback's learners need no account, and a visitor meets the start at / (API revision `api--0000062`)
- 2027-01-02 18:16 UTC (12:16 PM CST Jan 2) `7f65387ca45e5b41d0afe2046730db380958b40f` Word finder: the last look-alikes from the review keep their own forms (API revision `api--0000065`)
