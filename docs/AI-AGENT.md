# Using RomTrace with an AI agent

An AI agent you already use, like Claude, can read your logs and work on your ROMs through RomTrace.
RomTrace gives it no way to reach the car itself: see [what it can and can't do](#what-it-is). For everything
else, see the [user guide](USER-GUIDE.md).

## Contents

- [What it is](#what-it-is)
- [Let it work on the ROM open in RomTrace](#the-rom-open-in-romtrace)
- [Options](#options)
- [Set it up in Claude Desktop](#claude-desktop)
- [Set it up in Claude Code](#claude-code)
- [Set it up in another agent app](#another-agent-app)

## What it is

`RomTrace.Mcp` lets an AI agent you already use, like Claude, work with your logs and ROMs: ask
it what's in a log, or to take 1 degree of timing out of some cells. It's in each
[release package](USER-GUIDE.md#install-it). The agent's app starts it, through MCP (the Model Context
Protocol, the common way agents use programs). RomTrace itself doesn't have to be running, unless
you want the agent to work on [the ROM open in it](#the-rom-open-in-romtrace). The agent's app
talks to RomTrace only through this program.

**What the agent can do:**

- List and analyze the logs in your log folder, and read values from them.
- See a log on a table (`log_on_table`): for each cell the car was in, how long it was there (in rows
  of the log), the knocks, and the lowest, average and highest of up to 5 columns. Rows and knocks
  go in the same cells as on the page's table when you replay the log. It needs `logger.json`. If
  the log doesn't have one of the table's axes, or has it in other units, the agent gets the reason
  and no cells. Nothing checks that the log is from that ROM's car, so check that yourself.
- Open ROMs in the folders you name with `--rom-folder`, and their subfolders, and read their tables.
- Change table cells and axes, or a range of them, only in memory, up to 500 at once. Each change
  shows the old and new values. No change can take a value past the definition's min or max, even
  with **Ignore the definition's min and max** on. That goes for other tables in the same bytes of
  the ROM too: if one would go past its limits, the change is refused. A value the ROM already had
  past a limit can stay or move back, and is marked in the list of changes. Where the definition
  gives no limits, the agent is told so. A change is also refused if it would change a switch or a
  checksum table in the same bytes, or turn a value into something that isn't a number.
- Save a changed ROM, only if you start it with `--allow-save`. It's always a new file beside the
  original, with the checksums fixed as **Save as...** does, and a text file listing every
  change (`<name>.changes.txt`). Bytes changed outside the tables and switches are only counted
  there, and together count as one change. A ROM whose checksums were wrong when it was opened
  isn't saved.

Agent apps can't take very long answers, so the agent gets big tables, logs and lists of changes
a part at a time.

**What it can't do:** reach the car or a cable, flash anything, write over a file, or open a ROM
in any other folder, except the one open in RomTrace while you let it. It can read switches and
checksum tables but not change them.

An agent can be wrong, and a wrong value can damage an engine. When its app asks whether it may
use `change_table` or `save_rom`, read what it wants to do, and don't pick **Always allow**: then
you wouldn't be asked again. Read the list of changes too, and open the new ROM in RomTrace to
check it. **Don't flash it yet:** saving has only been tested on a made-up ROM so far.

**What the agent reads is sent to the company that runs it** (Anthropic, for Claude):

- log values and column names
- ROM values, the ROM's ID and the car it's for
- the definitions' text, like table names and descriptions, and their file names
- file names and full paths, of ROMs and of the folders in Settings, which can have a customer's
  name in them

If you work on customers' cars, check that's allowed first.

## The ROM open in RomTrace

Normally the agent works on a copy of its own, and RomTrace doesn't show what it does. To let it
work on the ROM open in RomTrace instead, and see each change at once:

1. Open the ROM, and in the side bar's **ROM** tab turn on **Let an AI agent work on this ROM**.
   It's off for every ROM you open. While it's on, a line above the table says which ROM the agent
   can change, with a **Turn off** button.
2. Ask the agent to open "the ROM open in RomTrace": it uses `open_rom` with `openInRomTrace`. This
   needs no `--rom-folder`.

Each table the agent changes comes to the front, and the line under the table says so. The values it
changed have two green stripes in the bottom right corner; hover over one and it says "Changed by the
AI agent". The stripes stay after saving, until the ROM is closed or you change the value yourself.
If you're typing a value when a change comes, the page only says what the agent changed, and shows it
once you've finished. What you typed goes to the table you typed it for.

**What the agent can do there:** list and read the tables, change them, list the changes (yours
too), see a log on one, and save, if it was started with `--allow-save`. For a log, RomTrace only
gives the table's size and axes: the agent's program reads the log itself. The same limits and
checks hold as for a copy, and you can undo its changes as your own. Saving makes a new file beside
the ROM, with your own changes in it too. That file is then the one open in RomTrace, and undo
starts again from there.

**What it can't do there:** open another ROM, save over a file, change a setting, or reach the car or
your logs through RomTrace.

- While you [send changes to the car](LIVE-TUNING.md#step-5-tune), the agent can't change the tables that
  go there. What it changed before can reach the car only if you then click **Start from this table**, or
  undo or redo back to it.
- The switch goes off when you open another ROM, close or reload RomTrace's page (any of its tabs),
  or close RomTrace. What the agent changed stays, and it's told why it can't go on. The line above
  the table tells you why too.
- While the switch is on, the agent can't open another copy, even if RomTrace is busy or
  another agent has its ROM. It never works on a copy when you asked for the ROM in RomTrace:
  every answer says which of the two it is.
- If RomTrace doesn't answer in time, the agent says it isn't known whether a change was made. Look
  in RomTrace.
- Only one agent at a time can work there, and only one RomTrace can have its switch on.
- Run RomTrace and the agent's app as the same user, and on Windows both as administrator or neither.
  Use the two programs from the same release.
- It's for programs on this computer: on Windows, RomTrace refuses sign-ins over the network.
- While the switch is on, any other program you run here could use it too. It would reach only that
  ROM's tables, never the car. `--allow-save` is checked by `RomTrace.Mcp` only, so another
  program could save new files beside the ROM without it, but never over a file.
- Another program on this computer could also act as RomTrace's page. It could then do all the page
  can: turn this switch on, connect to the car, and send changes to it too. That includes an AI
  agent that can run commands. So only run programs and agents you trust.
- What the agent reads there is sent to the company that runs it too, as above.

## Options

| Option | What it does |
|--------|--------------|
| `--rom-folder <full path>` | Lets the agent open the ROMs in this folder and its subfolders. Give it once for each folder. Without it, the agent can't open any ROM file, only the ROM open in RomTrace while you let it. |
| `--allow-save` | Lets the agent save a changed ROM as a new file, the one open in RomTrace too. Off by default: leave it out, and the agent can't write any file. |

The log folder and the ECU definitions folder are the ones in RomTrace's [Settings](USER-GUIDE.md#settings).
The paths below are examples: use the folder you unpacked RomTrace to, and your own ROM folder.
On macOS and Linux the program is `RomTrace.Mcp`, without `.exe`.

## Claude Desktop

1. In Claude Desktop's settings, open **Developer** and click **Edit Config**. It shows you a file
   called `claude_desktop_config.json`. Open it in a text editor.
2. Add RomTrace to it. Each `\` in a path is written twice. If the file has an `mcpServers`
   part already, add only the `romtrace` part to that.

   ```json
   {
     "mcpServers": {
       "romtrace": {
         "command": "C:\\RomTrace\\RomTrace.Mcp.exe",
         "args": [ "--rom-folder", "D:\\ROMs\\My car" ]
       }
     }
   }
   ```

   To let it save ROMs too, add `"--allow-save"` to the end of `args`, after a comma.
3. Save the file, quit Claude Desktop fully and start it again.
4. Ask it something like "List my RomTrace logs". It asks you before it uses a tool: read what it
   wants to do, and don't pick **Always allow** for `change_table` or `save_rom`.

## Claude Code

In a terminal (on Windows, use Command Prompt: PowerShell can leave out the `--`):

```
claude mcp add --scope user romtrace -- "C:\RomTrace\RomTrace.Mcp.exe" --rom-folder "D:\ROMs\My car"
```

`--scope user` makes it work in whichever folder you start Claude Code. `/mcp` in Claude Code
shows whether it started.

To let it save ROMs too, take it out first, then add it again with `--allow-save` at the end:

```
claude mcp remove --scope user romtrace
claude mcp add --scope user romtrace -- "C:\RomTrace\RomTrace.Mcp.exe" --rom-folder "D:\ROMs\My car" --allow-save
```

## Another agent app

Any app that can start a local MCP server over standard input and output (stdio) will do. Its
settings ask for:

- the command: `C:\RomTrace\RomTrace.Mcp.exe`
- the arguments, each on its own: `--rom-folder`, `D:\ROMs\My car`, and `--allow-save` if it may save

If it doesn't start, the app's log for the server says why.
