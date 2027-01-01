<p align="center"><img src="assets/banner.png" alt="Box: a second desktop in a window" width="100%"></p>

# Box

A second Windows desktop that lives in a window. Run programs in it while you keep using your own desktop.

It has its own windows, mouse and keyboard focus, so a game, a long install or a second sign-in can stay out of your way. I built it to run Roblox next to whatever else I'm doing. It uses a Windows feature called child sessions, so there is no virtual machine and no driver.

![Box setup screen](screenshot.png)

![Box in its six themes](assets/themes.png)

## Get started

You need Windows 11. I have only tested it on Windows 11 Pro (25H2).

1. Download the zip from the [latest release](https://github.com/emrisca/Box/releases/latest) and extract it to a folder you will keep. Or build it yourself: download this repo and double-click `build.cmd`, which uses the compiler that ships with Windows.
2. Open `Box.exe`. It is not signed, so Windows may warn you the first time.
3. Turn on **Second desktop**. The other switches are optional.
4. When the light at the top turns green, click **Start Box**. If Windows asks you to sign in, use your password, not your PIN.

**Remember password** is optional. It saves your Windows password on your PC, encrypted for your account, so Box doesn't have to ask. Programs running as you could still decrypt it.

The **Options** tab has a theme (Default, Sunflower, Sunflower Ink, Tartan Knight, Amber Grove or Watchers), a picture size limit, a program to open when Box signs in (not with a second account) and always on top (also the pin in the title bar). The update notice is on unless you turn it off: when the start screen opens, it asks GitHub for the latest release and shows a link if there is a newer one. Nothing is downloaded.

## A desktop for an agent

The **Agent** tab lets an AI agent see and use the Box desktop while you keep using yours. It is off until you turn it on.

1. Turn on **Agent mode**, and pick the account Box signs in as.
2. Click **Copy** under **Connect an agent** and paste it into your agent's MCP settings.
3. Sign out of Box if it is running, then **Start Box**.

**What an agent can do**

- Read the screen as named buttons and fields (not every app exposes them), click, type, manage windows and wait for things.
- Click a control by its name, and hear what new text appeared after a click or key press.
- Read a whole web page or document, including what is scrolled out of sight, and list its links.
- Save text results to the drop box's `out` folder, without needing Commands and files.
- Tell you it is finished: a short chime on your desktop, and the Box taskbar button lights up (**Done chime**, on). It sounds once per task.
- One call for common jobs: flip Settings switches, set the wallpaper, download a file, list, install or remove apps (asks first), or open a page and get its text.
- Tile windows: the pointer picks each up by its title bar and drags it into a grid, columns or rows.
- Say when a program it opened shows no window, for example because it is already running on your desktop.
- Make the Box desktop bigger when programs will not fit, if you turn on **Let agents resize Box** (off).
- Several steps in one call. Actions answer with what changed, so pictures are only sent when asked for, whole, half size, one area or just what changed.
- Use your **drop box** (`Public Documents\Box Drop`): add files on the Agent tab or drop them on Box's title bar, and collect results from `out`.
- Follow a task you showed it: click **Teach** in the Box title bar, do it once, click **Stop rec**. Box saves the steps in `recipes` for the agent to read and adapt. It never replays them by itself, and passwords are left out. Do not use it in games.
- Run on a schedule: ask an agent that has its own scheduler (Hermes does) to do a task every morning, with **Let agents start Box** on.

**Your side**

- **Ask before risky steps** (on): you get Allow or Deny before a delete, send, buy, install and the like. It goes by the button's name or the command, so it can miss things.
- **Ask before sending messages** (on): you get Allow or Deny before it presses Enter in a box named for messages, replies or comments. It goes by the box's name, so it can miss some.
- **Take over**: the button in Box's title bar pauses the agent until you click **Hand back**. Clicking or typing in Box does not pause it, and does reach the programs there. The title bar also says when it is working; click that to stop it.
- **Agent cursor** (on): an orange pointer ([Lucide](THIRD-PARTY.md)) sweeps to each target, outlines the control, ripples on clicks and says what it is doing, or why if the agent adds a note. It is left out of the pictures the agent sees. While the agent is in control the ordinary arrow is hidden inside Box; click **Take over** and it comes back.
- **Live mini view** (on): a small picture on top of your desktop while Box is minimized, updated every second.
- **Replay pictures** (on) and **Replay timeline**: step through what it did. Actions also go into `agent.log` (typed text is left out).
- **Commands and files** (off): run commands and read or write files directly. Under your own account it asks first. Turning it off does not stop an agent from typing into a terminal it can see.
- **Let agents start Box** (off): an agent may open Box and sign in with your saved password.

Minimizing moves Box off screen, because Windows stops drawing a minimized one. Click its taskbar button or the mini view to bring it back.

Agent mode is not a sandbox. Under your account the agent can reach your files and saved sign-ins, and any program running as you can use Box while it is on. With another account you need **Helpers for other accounts** once (admin). It always shares your PC and network.

After you update or rebuild Box, that other account still has the old copy. The start screen then shows **Helpers are out of date**: click **Update** (admin), sign out of Box and start it again.

`python tests/bench.py` checks agent mode inside a running Box ([more](https://github.com/emrisca/Box/blob/main/tests/README.md)).

## Quiet start

Startup programs also launch when Box signs in. **Options, Quiet start, Choose** lists them; tick the ones you don't want there. Box closes those in its own desktop as they appear, so they may show for a moment. Your main desktop and Windows' startup settings stay as they are. It works only while Box signs in as you, programs running as administrator can't be closed, and opening a ticked program yourself in the first few seconds after it appears closes it too.

## More

**Second account** is optional. Box creates a standard Windows account with its own files and sign-ins, and you install your games again inside it. It keeps a copy of Box in `C:\ProgramData\Box` for that account. Right-click the row to remove the account and its files. This is separation, not a security boundary. It is new and has not been tested on many PCs.

Buttons marked **admin** show a Windows permission prompt. Each one can be turned off again, and **Undo all setup** turns off everything except the password sign-in switch, which has its own button.

## While playing

- **Ctrl+Alt+Esc** (left Ctrl) gets you out: it frees the mouse and puts Box behind your other windows, even when pinned. Programs inside keep running.
- The speaker button in the title bar mutes Box without touching your other sound.
- If the connection drops, Box says why in plain words and offers **Reconnect**. If Windows' remote display driver crashes, Box reconnects by itself.
- Drag an edge to resize the window, or double-click the title bar to maximize it. The picture follows the window's size. If a big window feels slow, lower **Picture size** in Options.
- **Ctrl+Alt+Enter** (left Ctrl) fills the whole screen, and back. Rest the pointer on the top edge to get the title bar.
- Some programs run only once per PC. Close them on your main desktop first (Roblox is one).
- **Right Ctrl** keeps the mouse inside the window. Press it again to let go.
- To turn the camera without hitting an edge, turn on Shift Lock, then press **Ctrl+Alt+\\**.

## What doesn't work yet

- Turning by holding right click stops at the edge of the window.
- Box is not a security boundary. Unless you set up a second account, the second desktop uses your account and your files. It always shares your PC and network.
- Your startup programs may open a second time inside it.
- Roblox ran fine for me, but an update could change that. Box does not hide from anti-cheat and never will. Use it at your own risk.

## Thanks

[second-seat](https://github.com/cziberpv/second-seat) worked out much of how child sessions behave. Box is separate code and is not affiliated with Roblox or Microsoft.

## License

[MIT](LICENSE)
