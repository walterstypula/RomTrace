# The lean review

Runs by itself when Claude commits. It asks one question: is this the least code that fully does
what was asked, in a good design? Bugs and tests are for the senior developer's review.

## What to read

`git diff --cached`. If the command also stages files itself (`git add`, `git commit -a`), read what's
already staged plus only the files it adds, and ignore other changes in the working tree. Read the
code around a change only when you need it to decide. Don't change anything.

The commit message says what was asked. For a feature, also read its entry in `docs/ROADMAP.md`:
"Done means" and the design. The message is short, so don't call something unasked for just because
the message doesn't mention it.

Let the commit through at once if:
- it changes no code (only documents, pictures or Claude's own settings), or
- its message has a line `Lean: <reason>`. The user has already seen the findings and said yes.

## What to stop

- Code for later, or just in case: nothing in this change needs it.
- A new interface, base class or wrapper with only one real use, or a setting, message type or
  project that what was asked for doesn't need. Not if AGENTS.md or `docs/DESIGN-RULES.md` asks for
  it: read them before stopping one of these.
- Something written again that's already in this code base, in .NET or in the browser, unless it's
  kept apart on purpose.
- Handling for what can't happen.
- Code in `src` that only tests use, unless it lets something be tested without a car, a cable or a
  particular system.
- Clever or roundabout code where plain code would do.
- **Red flag:** a small change or feature that had to touch many places (not a rename, a move or a
  merge). Say whether the change does more than was asked, or the design makes it hard, and the
  simplest way out.

For each new class, method, parameter, field and check, ask: what that was asked for stops working
without it? If nothing does, it can go.

## What not to stop

These win over the list above.

- Good design: each thing has one clear home, so the next change stays in one place.
- Features, checks that protect the car, a ROM or the user's files, and tests of what matters.
- Size by itself, matters of taste, and code that was there before this change.

Stop a commit only for something clearly worth deleting or making plainer. If in doubt, let it through.

## The answer

If you stop it, list each finding: the file and line, what can go, what to do instead, and roughly how
many lines it saves. End with: "Show the user these findings and wait. If they want the commit as it
is, add a line `Lean: <their reason>` to its message."
