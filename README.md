<p align="center"><img src="assets/banner.png" alt="Box: a second desktop in a window" width="100%"></p>

# Box

A second Windows desktop in a window, for you or an AI agent.

It has its own windows, mouse and keyboard focus, so you can run a game, a long install or an agent there and keep using your own desktop. It uses a Windows feature called child sessions. There is no virtual machine and no driver.

![Box setup screen](screenshot.png)

![Box in its six themes](assets/themes.png)

## Get started

You need Windows 11. I have only tested it on Windows 11 Pro (25H2).

The quick way is one line in PowerShell. It downloads the latest release, checks its checksum, puts Box in your user folder and adds it to the Start menu, without administrator rights:

```powershell
irm https://raw.githubusercontent.com/emrisca/Box/main/install.ps1 | iex
```

Box is not signed, and installing this way skips the warning Windows shows for downloads, so [read the script](install.ps1) first if you like. Run it again to update. To remove Box, click **Undo all setup**, close it, then run the script with `-Uninstall`.

Or by hand:

1. Download the zip from the [latest release](https://github.com/emrisca/Box/releases/latest) and extract it to a folder you will keep. Or download this repo and double-click `build.cmd`, which uses the compiler that ships with Windows.
2. Open `Box.exe`. It is not signed, so the first time Windows says **Windows protected your PC**. Click **More info**, then **Run anyway**. On a new PC the **Set up** tab walks you through it one step at a time, ending with an agent working in Box.
3. Turn on **Second desktop**. The other switches are optional.
4. When the light turns green, click **Start Box**. If Windows asks you to sign in, use your password, not your PIN.

Buttons marked **admin** show a Windows permission prompt. Each can be turned off again, and **Undo all setup** turns off everything except the password sign-in switch, which has its own button.

## Agent mode

The **Agent** tab lets an AI agent see and use the Box desktop while you keep using yours. It is off until you turn it on.

1. Turn on **Agent mode** and pick the account under **Box signs in as** on the front page.
2. Click **Copy** under **Connect an agent** and paste it into your agent's MCP settings.
3. Sign out of Box if it is running, then **Start Box**.

### What an agent can do

**See and control**

- Read the screen as named buttons, fields and switches (not every app exposes them).
- Click, type and scroll by name, hold Ctrl or Shift while clicking, manage windows, and wait for things to appear or disappear.
- Fill in a whole form in one call.
- Run several steps in one call. Each action answers with what changed and what new text appeared, so pictures are only sent when asked for: whole, half size, one area or just what changed.
- Tile windows by dragging them into a grid, columns or rows.
- Say when a program it opened shows no window, for example because it is already running on your desktop.
- Make the Box desktop bigger, if you turn on **Let agents resize Box** (off).

**Get things done in one call**

- Read a whole web page or document, including what is scrolled out of sight, and list its links.
- Read text that is only a picture, as in games, images and videos, and click it. It uses the text recognition built into Windows, on your PC. It can misread small or unusual lettering.
- Click words by name even when they are only a picture, and wait for words, a colour or a change to show on screen.
- Learn a task: save what it just did as a script, get it offered when it opens that program or site again, prove each run with a success check, mend a step that breaks, and see run counts and times.
- Save a task as a script and run it again in one call, with **if**, **repeat** and checks. Steps go through the same permissions and questions as single actions, and a script Box did not save asks you before its first run. Scripts live in the `scripts` folder next to Box and never hold passwords.
- **Watch and react:** rules that run inside Box without the agent, such as clicking a popup away or clicking each newly shown number, for things too quick to look at. Small fixed places can be read cell by cell, and a font with awkward digits can be taught.
- Listen to what Box plays: wait for a sound or for quiet, or save a few seconds as a WAV file.
- Save a picture of an icon or game piece and find, click or wait for it. It has to be the same size and the right way up.
- Keep short notes about a program or website, and get them back when it opens it (the `notes` folder next to Box).
- Read the notifications Windows has kept for the account, if you turn on **Let agents read notifications** (off). Under your own account that includes yours. Windows does not deliver new notifications inside the second desktop.
- Open a page and get its text.
- Flip Windows Settings switches, set the wallpaper or download a file. Downloading programs needs **Commands and files**.
- List, install or remove apps. Installing and removing ask you first.
- Force a frozen program to quit. It asks you first while **Ask before risky steps** is on.
- Run long commands in the background and check on them, with **Commands and files** on.

**Work with you**

- Use your **drop box** (`Public Documents\Box Drop`): add files on the Agent tab or drop them on Box's title bar, and collect results from `out`.
- Follow a task you showed it: click **Teach** in the title bar, do it once, click **Stop rec**. Box saves the steps in `recipes` for the agent to read and adapt. It never replays them by itself, and passwords are left out. Do not use it in games.
- Tell you it is finished with a short chime and a lit taskbar button (**Done chime**, on).
- Run on a schedule: ask an agent that has its own scheduler (Hermes does) to do a task every morning, with **Let agents start Box** on.

### Your side

- The agent can ask you a question, or ask you to sign in, in a small window on your desktop. Never type a password there.
- Your own mouse stays where you put it while an agent works.
- Agents cannot see or do anything while your PC is locked; Box tells them so.
- While an agent is working, the Box window is view only, so your mouse passing over it cannot move the agent's pointer. **Take over** gives you control; it also comes back on its own 30 seconds after the agent stops.
- A click by position is refused if another window, or different content, has turned up at that spot since the agent last looked.
- **Phone viewer** (off): watch Box from your phone or another computer, **Take over**, **Stop** and answer the agent's questions. No clicking or typing from there. **Allow or Deny from the phone** is a separate switch, off by default. It needs [Tailscale](https://tailscale.com) on both devices, listens on your Tailscale address only, and opens with a link that holds a secret key. Anyone who has the link and is on your tailnet can use it. It works while the Box window is open.
- Replay pictures are kept small: the newest 200, at most 50 MB and a week old.
- **Take over** pauses the agent until you click **Hand back**. Your clicks and typing in Box do not pause it by themselves. **Stop** in the title bar stops it.
- **Ask before risky steps** (on): Allow or Deny before a delete, send, buy, install and the like. It goes by the button's name or the command, so it can miss things.
- **Ask before sending messages** (on): Allow or Deny before it presses Enter in a message, reply or comment box. It goes by the box's name, so it can miss some.
- **Agent cursor** (on): an orange pointer ([Lucide](THIRD-PARTY.md)) shows where it is going and what it is doing. It is left out of the pictures the agent sees. The ordinary arrow is hidden inside Box until you click **Take over**.
- **Live mini view** (on): a mini player on your desktop while Box is minimized, with what the agent is doing and **Take over**, **Stop** and close buttons. Drag to move it, drag its top left corner to resize, click the picture to bring Box back.
- **Replay pictures** (on) and **Replay timeline**: step through what it did. Actions are also logged in `agent.log`, without typed text.
- **Commands and files** (off): run commands and read or write files directly. Under your own account it asks first. While it is off, `open` also refuses shells, script programs and programs sitting in Downloads, Desktop or shared folders. It does not stop an agent from clicking on them or typing into a terminal it can see.
- **Let agents start Box** (off): an agent may open Box and sign in with your saved password.

Minimizing moves Box off screen, because Windows stops drawing a minimized one. Click its taskbar button or the mini view to bring it back.

> [!WARNING]
> Agent mode is not a sandbox. Under your account the agent can reach your files and saved sign-ins, and any program running as you can use Box while it is on. With another account, you need **Helpers for other accounts** once (admin). Box always shares your PC and network.

After you update or rebuild Box, that other account still has the old copy. When the start screen shows **Helpers are out of date**, click **Update** (admin). It offers to sign out of Box at the same time, which closes anything open there; then press **Start Box**.

`python tests/bench.py` checks agent mode inside a running Box ([more](https://github.com/emrisca/Box/blob/main/tests/README.md)).

## Keys and window

| Key or action | What it does |
|---|---|
| **Right Ctrl** | Keeps the mouse inside the window. Press again to let go. |
| **Ctrl+Alt+Esc** (left Ctrl) | Gets you out: frees the mouse and puts Box behind your other windows, even when pinned. |
| **Ctrl+Alt+Enter** (left Ctrl) | Full screen and back. Rest the pointer on the top edge for the title bar. |
| **Ctrl+Alt+\\** | After turning on Shift Lock, turns a game camera without hitting an edge. |
| Drag an edge, or double-click the title bar | Resizes or maximizes. The picture follows. |
| Speaker button | Mutes Box without touching your other sound. |

If the connection drops, Box says why and offers **Reconnect**. It reconnects by itself if Windows' remote display driver crashes.

## Options

- **Theme:** Default, Sunflower, Sunflower Ink, Tartan Knight, Amber Grove or Watchers.
- **Picture size:** lower it if a big window feels slow.
- **Open at sign in:** a program to start with Box (not with a second account).
- **Always on top:** also the pin in the title bar.
- **Quiet start:** tick the startup programs you don't want inside Box, and Box closes them as they appear. Your main desktop and Windows' startup settings stay as they are. It works only while Box signs in as you, and can't close programs running as administrator.
- **Update notice** (on): shows a link when GitHub has a newer release. Nothing is downloaded.

**Remember password** is optional. It saves your Windows password on your PC, encrypted for your account. Programs running as you could still decrypt it.

**Second account** is optional. Box creates a standard Windows account with its own files and sign-ins, and you install your games again inside it. **Box signs in as** on the front page switches between your account and this one in one step: it signs the other one out (which closes what is open there) and starts Box again. Each account keeps its own saved password, if you choose to save one. **Remove** on the same row deletes the account and its files. It is separation, not a security boundary, and has not been tested on many PCs.

## Limits

- Turning a camera by holding right click stops at the edge of the window.
- Without a second account, Box uses your account and your files.
- Your startup programs may open a second time inside it.
- Some programs run only once per PC (Roblox is one). Close them on your main desktop first.
- Roblox ran fine for me, but an update could change that. Box does not hide from anti-cheat and never will. Use it at your own risk.

## License

[MIT](LICENSE)
