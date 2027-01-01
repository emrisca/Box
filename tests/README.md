# Agent mode tests

`python tests/bench.py` drives `Box.exe mcp` the way an agent does, against a window with awkward controls
(`Target.cs`) and a web page (`page.html`) inside Box. Every task is checked against what the window or page
recorded, and reports time, tool calls and roughly how many tokens the agent had to read.

Box must be running with Agent mode on. Your own mouse and keyboard are not used.

- `--dev` tests the sources as they are now: it builds a second helper with its own pipe names and starts it
  inside the running Box, so no sign out is needed.
- Names run only those tasks: `python tests/bench.py --dev typing web_form`.
- The web tasks need Brave. `probe.py` is not part of the suite.

## Last measured (2560x1394 desktop, Windows 11 25H2)

| Task | Before tuning | After |
|---|---|---|
| Fill a small form | 5.4 s | 1.7 s |
| Type 600 characters | over 10 s, cut short by a test mistake | 1.5 s |
| 12 clicks in one call | 8.8 s | 3.7 s |
| One click | about 1.0 s | about 0.6 s |

## Not covered

Programs running as administrator and Windows' own permission prompts (an agent cannot reach them), games,
drag and drop between programs, more than one agent at a time, and a locked PC.

## Other checks

- `python tests/check.py` needs no Box desktop: permission rules, file handling and layouts. The GitHub build runs it.
  `--ui` adds the real Allow/Deny window, the mini player and the start screen in every theme.
- `python tests/bench.py --dev --popups` raises the real Allow/Deny window from an agent action and presses its buttons.

The Set up switches that need administrator rights are run against a scratch registry key. `--ui` also plays the done chime and checks the sound capture hears it. Not automated: the Second desktop and Second account switches, which change Windows itself.
