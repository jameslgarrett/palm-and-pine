# Contributing

Thanks for taking a look. Questions, bug reports and pull requests are welcome. For anything bigger than a fix, open an issue
first, so we can agree on it before you spend time.

## Set up

[Getting started](docs/user-guide/getting-started.md) lists what to install and how to start the app. The tests also need
Google Chrome.

```bash
dotnet test --project tests/MealPlanner.Tests
```

This starts the whole app on an empty throwaway database, so it can run beside your own copy.
[Testing the whole app](docs/user-guide/aspire-testing.md) explains how, and
[CLAUDE.md](CLAUDE.md) lists the conventions and the mistakes we made before.

## Pull requests

- Add a test for new behavior, and break the code on purpose once to see it fail.
- The backend is C# only, and the frontend is React with Tailwind.
- This repo is also a demo of Aspire. Prefer Aspire's own features over custom scripts.
- Never use real household data, in code, tests or pictures.

**The check "Guide matches this change" will be red, and that is fine.** The [user guide](docs/user-guide/README.md) has
pictures of every screen and is rebuilt for every merge. The maintainer does that as the last step.
