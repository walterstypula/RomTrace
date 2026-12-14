# Design rules

How RomTrace's projects are kept apart. Each project does its own job and doesn't know who uses
it. Check a design against these before building it, and the code against them in its review.

**Open for others to use, closed to changes for each of them.** A new feature uses an existing
project. That project isn't changed to know about the feature, so nothing in it names the
feature: no class, message, setting, comment or text on the screen.

**If the existing project has no way in, add a general one.** It must make sense without the new
feature, and the next feature must be able to use it. Add only what's needed now.

**What belongs to a feature stays with it.** Its switch, rules, limits, messages and wording go in
the feature's own project.

**What isn't used by everything gets a project of its own,** rather than going in
`RomTrace.Core`. The same goes for anything for one operating system, like the Windows, macOS and
Linux file windows.

**Each outside file format gets a project of its own,** behind an interface in the main project.
The rest of RomTrace uses only the interface.

**A test guards the important ones.** Where a project must never use another, a test fails if it
does.

## An example: the AI agent and the ROM editor

The AI agent can change the ROM that's open in the page. The first design put the agent's switch
and a method called `RunForAgentAsync` in the ROM editor. That was wrong: the editor would have
had to change for the agent, and again for the next feature that edits a ROM.

Instead:
- **The ROM editor** got one general way in: change the open ROM as one undo step, with the name
  of who did it. It doesn't mention an agent.
- **`RomTrace.AgentRom`** has everything about the agent: the switch, its limits and its messages.

A quick check: search the existing project for the new feature's name. There should be nothing to
find.
