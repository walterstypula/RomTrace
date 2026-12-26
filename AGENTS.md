# Working on RomTrace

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

## The team of agents

Besides the senior developer, `.claude/agents/` has an agent for each part of the work. In
Claude Code they're there by name; other tools: start a fresh agent with the instructions in
its file.

RomTrace is for people tuning their own Subaru and for professional tuners working on
customers' cars. The agents keep both in mind.

| Agent                | Use it                                                       | Changes             |
|----------------------|--------------------------------------------------------------|---------------------|
| `product-manager`    | To plan a feature: what the user needs and what "done" means. At the end, to check it does that. | `docs/ROADMAP.md` |
| `solution-architect` | To design a feature that adds a project, a message type, a setting or a file format, or touches several projects. | The Design part of the feature's roadmap entry |
| `backend-developer`  | To build the C# side of a piece of work, and its tests.      | C# code, tests and the README |
| `frontend-developer` | To build the page side (HTML, CSS, JavaScript).              | The page and the README |
| `qa`                 | After the developers: runs the tests, writes the ones still missing, and writes steps to try it with the simulator. | Tests only |
| `senior-developer`   | Before every commit (see above).                             | Nothing             |
| `auditor`            | Before a release, when adding a dependency or code from elsewhere, and after changes to file handling, logging, the web server or saving ROMs. | Nothing |

**Who runs it.** The agent you're working with (in Claude Code, the main session) leads: it
briefs each agent, in this order, and shows you what each one found or changed. The other
agents can't ask you anything themselves: they put their questions in their report, and the
lead brings your answers back to them. You decide what's done about every finding, and
nothing is committed until you ask.

**A feature** goes:
1. The product manager writes its entry in `docs/ROADMAP.md`, with its questions for you. The
   lead asks you, and the product manager fills in your answers.
2. The architect adds the design, if the feature needs one.
3. The product manager moves the entry to In progress. The back-end developer builds the C#
   side, then the front-end developer builds the page, one after the other, so they never
   change the same files at once.
4. QA tests it and fills in the missing tests.
5. If it changes file handling, logging, the web server, saving ROMs, what values can be
   written into one, or a dependency, the auditor checks it. Only then: a change that just
   sits near those doesn't need it.
6. The senior developer reviews the whole change. Then the product manager checks it against
   "Done means", and marks it done once you agree.

**A small change** (a fix or a tweak) needs only the developer, who writes its tests, and the
review. QA doesn't run: the lead does the full build and test run itself. Add the auditor only
if it changes any of the things in step 5. If the page changed, the lead also gives you the
developer's short list of what to look at, since the page has no automated tests. Several
small changes go together in one round of developer and review, not one round each.

**Findings you agree to** go back to the developer whose code it is (back end first, if both).
The same goes when the page needs something new from the back end after the back end is
finished. Then:
- If a fix changes what the code does, QA and the review run again (for a small change, only
  the review).
- If the fixes are only wording, comments, the README, tests added or made stricter, or names
  used only inside the code, they don't: the lead reads the diff of the fixes and does the
  full build and test run itself. The lead may also make such small fixes itself, without a
  developer. A name that's saved to a file or sent to the page isn't one of these: changing
  it can break old files or the page.

**Keep the cost down.** Each agent's file says which model it runs on: the developers, the
architect and the senior developer on the strongest; QA, the product manager and the auditor
on a cheaper one. Also:
- Start a fresh agent for each new piece of work, with a short brief. Send a follow-up to the
  same agent only for a quick fix to what it has just done: every follow-up sends its whole
  history again.
- When QA and the review run again after fixes, the lead's brief names the fixes, and they
  look at those first. The review still reads the whole change, since a fix can break code
  it doesn't touch, and QA still runs every test.
- The person you're working with starts a new Claude Code session for each new feature. The
  roadmap and the git history hold what it needs.
- The lead says how it's going at milestones (a design done, a change committed), not after
  every agent's report. Questions, review findings and failing tests don't wait for one.

`docs/ROADMAP.md` is the one list of what's planned, being built and done.

## Keep the code simple

A junior developer who has just joined the team must be able to read any file and follow
what it does and why. So:

- Plain, obvious code over clever or short code. No tricks, no unusual language features
  where a plain loop or `if` would do, no layers or abstractions until there's a real need.
- Names that say what things are. Small methods that do one thing.
- Comments that explain *why*, in plain English, wherever the reason isn't obvious.
- Comments are about the code they sit on. Don't name other classes, projects or settings in
  them ("as LoggerSession does", "see RomTrace.Core"): those go out of date when code moves.
  Naming something the code right there uses or returns is fine.
- The web page is plain HTML, CSS and JavaScript: no framework and no build step.
- Match the style of the code around you.

## Other rules

- **No RomRaider data in the repo.** Never commit a real `logger.xml` or `logger.json`, or
  real parameter values copied from one. Test data is made up (see
  `tests/RomTrace.Tests/TestData/sample-logger.json`).
- **Tests run without a car or a cable.** Use the simulator (`SimulatedEcuConnection`), fakes
  like `TestDevice`, and temporary folders, never the user's own `.romtrace` folder.
- **Build with no warnings, and run the tests** before saying something works. Set TEMP
  and TMP to the repository's `.tmp` folder first, so the build's own files stay in the
  repository. Then run `dotnet test RomTrace.slnx -c Release --nologo -v q`: Release, as
  that's what's shipped, and some things differ in a Debug build (like the simulator being
  shown). After it, `dotnet build-server shutdown`, so no build process is left running and
  holding files. If a tool under `Tools` changed, run its own solution's tests too.
  - **QA** runs the whole solution like that, every round, or the lead does when QA doesn't
    run. That run is the final check, and where build warnings are caught.
  - **Developers** run only the test projects that use the code they changed
    (`dotnet test tests/<project> -c Release --nologo -v q`), so the full run isn't done
    twice.
- **Keep the projects apart.** Follow `docs/DESIGN-RULES.md`: check a design against it before
  building, and the code against it in the review.
- **Each outside file format in a project of its own.** When RomTrace reads more than one
  format of the same thing (like ECU definitions in RomTrace's JSON, EcuFlash's XML and
  RomRaider's XML), or keeps reading an older one, the main project defines an interface, and
  each format implements it in its own csproj. The rest of RomTrace uses only the interface,
  so everything about one format stays in its project.
- **Keep the code base lean.** The least code that fully does what was asked, in a good design. When
  Claude Code commits, a hook (`.claude/settings.json`) has the change reviewed against
  `.claude/lean.md` and stops it if it's over-engineered. Commit with `git commit ...` from the
  repository's folder, not `git -C`, so the hook sees it. If the review didn't run, or in another
  tool, do it yourself before committing. When it stops a commit, show the user what it found. The
  `Lean: <reason>` line that lets a commit through needs the user's yes, and so does planning a new
  project.
- **READMEs and guides are short and plain**, like the existing ones. Update them when behaviour changes:
  how to use RomTrace goes in the guides in `docs` (`USER-GUIDE.md`, `LIVE-TUNING.md`, `AI-AGENT.md`), and
  how to build and work on it in the README. Say each thing in one place, and keep each table of
  contents right.
- **Commit messages are short**: a one-line summary, then a few lines on what and why if needed.
