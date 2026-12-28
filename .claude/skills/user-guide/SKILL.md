---
name: user-guide
description: Build the complete user guide in docs/user-guide - fresh screenshots of every screen and of the Aspire dashboard, plus text that matches the app as it is now. Required before every merge - a hook refuses `gh pr merge` until it is done, so use this whenever you are about to merge, are asked to merge or finish a pull request, or see "user guide was built for an earlier version". Also use it when asked to update, check or extend the guide, the documentation or its screenshots.
---

# The user guide

Every merge ships a complete guide, built for exactly what is being merged. It has two readers: someone in the household
who wants dinner sorted, and a developer who opened this repo to see how a real app uses Aspire. Serve both.

The pictures come from the Aspire integration tests: the same fixture starts the whole app with a clean sample household,
walks through every screen, and then photographs the Aspire dashboard that watched it happen.

`G=.claude/skills/user-guide/scripts/guide.sh` in the commands below. Capturing needs what the tests need: Docker, Node
20.19 or newer first on `PATH`, Google Chrome and the Aspire CLI.

## Build it

1. **Finish the change first.** Any edit outside `docs/user-guide` makes the guide out of date again. If `main` has moved
   on, merge it into the branch now for the same reason, and run the tests.
2. **See what changed:** `$G changes`.
3. **Cover new screens.** For a new or changed screen, add or adjust its step in
   `tests/MealPlanner.Tests/GuideScreenshots.cs`, using the sample data a reader could recreate.
4. **Take the pictures:** `$G capture` (about a minute).
5. **Look at every picture**, all of them, not only the changed ones. This is the one moment a person's view of the whole
   app gets checked. Look for cut-off text, half-loaded screens, error messages, and anything private: this computer's
   name, a real address, a real household. Fix the capture or the app, not the picture. Tell the user about app bugs.
6. **Update the text.** Read each chapter next to its pictures and the code of its screens, and correct whatever is no
   longer true: button names, order of steps, limits, commands. Rewrite a section that has been patched too often.
7. **Check it:** `$G finish`. It fails if a link is dead, a picture is unused, or a screen or Aspire resource is missing
   from the guide, and otherwise records that the guide matches the project.
8. **Commit `docs/user-guide`** to the pull request's branch and push, if the user has asked for the merge or the pull
   request. Then merge.

## Chapters

| File | For |
| --- | --- |
| `README.md` | What the app does, and a list of all chapters |
| `getting-started.md` … `claude-desktop.md` | The household: one chapter per job, in the order a week goes |
| `server.md` | Whoever runs the app: putting it on a server, and how Aspire makes the Compose file |
| `aspire-tour.md` | Developers: what each line of `AppHost.cs` gives us, and the dashboard |
| `testing-walkthrough.md` | Developers: every kind of test, seeds and stand-ins, and the same by hand with the Aspire CLI |
| `aspire-testing.md` | Developers: how the tests start the real app |
| `seeding.md` | Developers: ready-made households for tests and for trying things out |
| `analytics.md` | Beginners: funnels, goals, campaigns and two versions of a page, with pretend visitors in Umami |
| `troubleshooting.md` | Both: symptoms first, then the fix |

Give a new feature a section in the chapter for its job. Add a chapter only for a new job, and link it from `README.md`.

## Writing

- Name things exactly as the screen does, in bold: **Mark as Dining Out**. Copy the words from the picture or the code.
- Say what to do, then what happens. Skip what the picture already shows.
- Say what a feature does not do when someone could reasonably expect it, such as ordering that is switched off.
- Put a screen's address in code marks once (`/recipes`), and each Aspire resource's name too. `finish` looks for them.
- In the Aspire chapters, quote our real code and say what it saves us. Check claims about Aspire with
  `aspire docs search "<topic>"`; it changes between versions.
- Phone pictures: `<img src="images/recipes.jpg" width="260" alt="…">`, with an `alt` that says what is shown. Wide ones:
  `![…](images/dashboard-graph.jpg)`.
- In `testing-walkthrough.md` and `analytics.md`, a `csharp`, `ts`, `xml` or `sh` block is a quote, and `WalkthroughTests` fails
  when no file has that code. A line with only `…` leaves something out. Use `diff` for code the reader writes, and `bash` for commands.
- `Terminal.SaveAsync` photographs what a command really printed. Hide passwords there, as in `terminal-seed`.
- Never write in features that are planned. The guide describes this version only.

## How the merge check works

`docs/user-guide/.built-for` holds a fingerprint of every file outside the guide. Before `gh pr merge`, a hook in
`.claude/settings.json` works out what `main` would contain after the merge and compares. A GitHub check on pull requests
does the same, for merges made on github.com. Never edit `.built-for` by hand or work around the hook: a merge without
its guide is the one thing the owner asked to prevent. If the check itself is wrong, fix the script and say so.
