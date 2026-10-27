# Working on SsmLogger

Instructions for AI coding agents (and a handy checklist for people). [README.md](README.md)
says what the projects are and how they fit together; read it first.

## Before any commit: a senior developer review

Before every commit, have the change reviewed by a **senior developer agent**: a separate
agent that reads the whole diff as a senior developer on this team would. In Claude Code,
that's the `senior-developer` agent in `.claude/agents/`. Other tools: start a fresh agent
with the same instructions (they're in that file).

- **Show the person you're working with everything the review found, and wait.** They
  review the findings too, and decide what gets fixed. Don't change anything because of the
  review until they say so.
- Then fix what they agreed to, and say what you changed.
- Never commit without being asked to.

## Keep the code simple

A junior developer who has just joined the team must be able to read any file and follow
what it does and why. So:

- Plain, obvious code over clever or short code. No tricks, no unusual language features
  where a plain loop or `if` would do, no layers or abstractions until there's a real need.
- Names that say what things are. Small methods that do one thing.
- Comments that explain *why*, in plain English, wherever the reason isn't obvious.
- Comments are about the code they sit on. Don't name other classes, projects or settings in
  them ("as LoggerSession does", "see SsmLogger.Core"): those go out of date when code moves.
  Naming something the code right there uses or returns is fine.
- The web page is plain HTML, CSS and JavaScript: no framework and no build step.
- Match the style of the code around you.

## Other rules

- **No RomRaider data in the repo.** Never commit a real `logger.xml` or `logger.json`, or
  real parameter values copied from one. Test data is made up (see
  `tests/SsmLogger.Tests/TestData/sample-logger.json`).
- **Tests run without a car or a cable.** Use the simulator (`SimulatedEcuConnection`), fakes
  like `TestDevice`, and temporary folders, never the user's own `.ssmlogger` folder.
- **Build with no warnings, and run all the tests** (`dotnet test SsmLogger.slnx`) before
  saying something works.
- **READMEs are short and plain**, like the existing ones. Update them when behaviour changes.
- **Commit messages are short**: a one-line summary, then a few lines on what and why if needed.
