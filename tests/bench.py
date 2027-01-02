"""Agent mode benchmark. Box must be running with Agent mode on.

    python tests/bench.py [name ...]

Drives `Box.exe mcp` the way an agent does, against tests/Target.cs running inside Box. Each task is checked
against what the window itself recorded, and reports time, tool calls and an estimate of the tokens the agent
had to read (text characters / 4, pictures width * height / 750).
"""
import base64, json, os, re, shutil, struct, subprocess, sys, threading, time, winreg

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
EXE = os.path.join(ROOT, "Box.exe")
STATE = os.path.join(HERE, "target.state")
TARGET = os.path.join(HERE, "target.exe")
HERE_PAGE = os.path.join(HERE, "page.html")


def build():
    csc = os.path.join(os.environ["WINDIR"], r"Microsoft.NET\Framework64\v4.0.30319\csc.exe")
    subprocess.run([csc, "/nologo", "/target:winexe", "/out:" + TARGET, "/r:System.Windows.Forms.dll",
                    "/r:System.Drawing.dll", os.path.join(HERE, "Target.cs")], check=True)


def dev():
    """The working copy of the sources, with its own pipe names, beside the installed Box: its helper runs inside
    Box (started by the installed one), so changes to it are tested without signing Box out."""
    global EXE
    # Another account cannot read this folder, so its test copy goes where everyone can.
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, r"Software\Box") as key:
            account = winreg.QueryValueEx(key, "SignInAs")[0]
    except OSError:
        account = ""
    # Another account's helper cannot be ended from here, so each build gets its own folder and pipe names.
    tag = str(int(time.time()) % 100000) if account else ""
    folder = os.path.join(os.environ["PUBLIC"], "Documents", "Box Drop", "dev" + tag) if account else os.path.join(HERE, "dev")
    # earlier test builds: remove what is no longer running
    shared = os.path.join(os.environ["PUBLIC"], "Documents", "Box Drop")
    for old in (os.listdir(shared) if os.path.isdir(shared) else []):
        if re.fullmatch(r"dev\d*", old):
            shutil.rmtree(os.path.join(shared, old), ignore_errors=True)
    os.makedirs(folder, exist_ok=True)
    if account:
        # the window and page under test must be readable from that account too
        global TARGET, STATE, HERE_PAGE
        for item in ("target.exe", "page.html"):
            shutil.copy(os.path.join(HERE, item), folder)
        TARGET, STATE, HERE_PAGE = os.path.join(folder, "target.exe"), os.path.join(folder, "target.state"), os.path.join(folder, "page.html")
    for image in ("boxdev.exe", "boxdevhost.exe"):
        subprocess.run(["taskkill", "/F", "/IM", image], capture_output=True)
    time.sleep(0.5)
    sources = []
    for name in sorted(os.listdir(ROOT)):
        if name.endswith(".cs"):
            with open(os.path.join(ROOT, name), encoding="utf-8-sig") as f:
                code = f.read().replace('"Box.agent.', '"Box.dev%s.' % tag).replace("Local\\\\Box.agent", "Local\\\\Box.devagent" + tag)
            with open(os.path.join(folder, name), "w", encoding="utf-8") as f:
                f.write(code)
            sources.append(os.path.join(folder, name))
    net = os.path.join(os.environ["WINDIR"], r"Microsoft.NET\Framework64\v4.0.30319")
    flags = [os.path.join(net, "csc.exe"), "/nologo", "/lib:" + net + "\\WPF"]
    flags += ["/r:%s.dll" % r for r in ("PresentationFramework", "PresentationCore", "WindowsBase", "System.Xaml", "System.Windows.Forms",
              "System.Drawing", "System.Core", "System.Security", "Microsoft.CSharp", "System.Web.Extensions", "UIAutomationClient", "UIAutomationTypes")]
    flags += ["/r:System.Runtime.dll", "/r:System.Runtime.WindowsRuntime.dll"] + ["/r:" + os.path.join(os.environ["WINDIR"], r"System32\WinMetadata", "Windows.%s.winmd" % n)
                                                                                   for n in ("Foundation", "Graphics", "Media", "Globalization")]
    flags += ["/resource:%s,%s.txt" % (os.path.join(ROOT, "assets", n + ".txt"), n) for n in ("sunflower", "tartan", "grove")]
    flags += ["/resource:%s,done.wav" % os.path.join(ROOT, "assets", "done.wav")]
    box, host = os.path.join(folder, "boxdev.exe"), os.path.join(folder, "boxdevhost.exe")
    subprocess.run(flags + ["/target:winexe", "/main:Home", "/out:" + box] + sources, check=True)
    subprocess.run(flags + ["/target:winexe", "/main:DevHost", "/out:" + host] + sources + [os.path.join(HERE, "DevHost.cs")], check=True)
    real = Agent()
    subprocess.Popen([host] + ([account] if account else []), creationflags=0x00000008)   # detached
    real("open", target=box, arguments="agent")
    EXE = box
    mine = Agent()
    for _ in range(40):
        mine("list_windows")
        if not mine.error:
            return
        time.sleep(0.5)
    sys.exit("the test helper inside Box did not connect")


class Agent:
    def __init__(self):
        self.p = subprocess.Popen([EXE, "mcp"], stdin=subprocess.PIPE, stdout=subprocess.PIPE)
        self.n = 0
        self.reset()

    def reset(self):
        self.calls, self.tokens, self.log = 0, 0, []

    def __call__(self, tool, **arguments):
        self.n += 1
        message = {"jsonrpc": "2.0", "id": self.n, "method": "tools/call", "params": {"name": tool, "arguments": arguments}}
        self.p.stdin.write((json.dumps(message) + "\n").encode())
        self.p.stdin.flush()
        start = time.time()
        result = json.loads(self.p.stdout.readline())["result"]
        text, pixels = "", 0
        for c in result["content"]:
            if c["type"] == "text":
                text += c["text"] + "\n"
            else:
                w, h = struct.unpack(">II", base64.b64decode(c["data"][:40])[16:24])
                pixels += w * h
        cost = len(text) // 4 + pixels // 750
        self.calls += 1
        self.tokens += cost
        self.log.append((tool, round(time.time() - start, 2), cost, result["isError"]))
        self.error = result["isError"]
        return text

    def ref(self, screen, kind, name):
        found = re.search(r'^(e\d+) %s "%s"' % (kind, re.escape(name)), screen, re.M)
        if not found:
            raise AssertionError("no %s named %r in read_screen" % (kind, name))
        return found.group(1)

    def at(self, screen, name, kind=r"\w+"):
        found = re.search(r'^e\d+ %s "%s".*@ (\d+),(\d+)' % (kind, re.escape(name)), screen, re.M)
        if not found:
            raise AssertionError("no %r in read_screen" % name)
        return int(found.group(1)), int(found.group(2))


def state():
    for _ in range(20):
        try:
            with open(STATE, encoding="utf-8-sig") as f:
                return dict(line.rstrip("\n").split("=", 1) for line in f if "=" in line)
        except OSError:
            time.sleep(0.05)
    return {}


def expect(key, value):
    for _ in range(30):
        if state().get(key) == value:
            return
        time.sleep(0.1)
    raise AssertionError("%s is %r, wanted %r" % (key, state().get(key), value))


def start(a):
    """A fresh copy of the target window, in front."""
    listed = a("list_windows")
    for line in listed.splitlines():
        if "| Box bench" in line or "| Question" in line:
            a("window", id=line.split("|")[0].strip(), do="close", screenshot=False)
    if os.path.exists(STATE):
        os.remove(STATE)
    a("open", target=TARGET)
    a("wait_for", window="Box bench", seconds=15)
    expect("ready", "yes")


# ------------------------------------------------------------ tasks, written as a sensible agent would do them
def fill_form(a):
    s = a("read_screen")
    a("steps", steps=[
        {"action": "click", "ref": a.ref(s, "edit", "Name")}, {"action": "type", "text": "Ada Lovelace"},
        {"action": "click", "ref": a.ref(s, "checkbox", "I agree")}, {"action": "click", "ref": a.ref(s, "radiobutton", "Large")},
        {"action": "click", "ref": a.ref(s, "button", "Save")}])
    now = a("read_screen")
    assert re.search(r'checkbox "I agree".*\(on\)', now) and re.search(r'radiobutton "Large".*\(selected\)', now), "switch states are not shown"
    expect("name", "Ada Lovelace"); expect("agree", "True"); expect("size", "Large"); expect("saves", "1")


def typing(a):
    s = a("read_screen")
    text = "Line one: héllo wörld ✓ {braces} +plus ^caret %percent\nLine two, not tabbed\n" + "The quick brown fox. " * 25
    a("steps", steps=[{"action": "click", "ref": a.ref(s, "document", "Notes")}, {"action": "type", "text": text}])
    expect("notes", text.replace("\n", "\\n"))


def dropdown(a):
    s = a("read_screen")
    a("click", ref=a.ref(s, "combobox", "Colour"))
    s = a("read_screen", find="Amber")
    a("click", ref=a.ref(s, "listitem", "Amber"))
    expect("colour", "Amber")


def long_list(a):
    s = a("read_screen", find="Item 97")
    if "Item 97" not in s:
        s = a("read_screen")
        x, y = a.at(s, "Item 3")
        for _ in range(8):
            a("scroll", x=x, y=y, amount=-10)
            s = a("read_screen", find="Item 97")
            if "Item 97" in s:
                break
    a("click", ref=a.ref(s, "listitem", "Item 97"))
    expect("item", "Item 97")


def tab_page(a):
    s = a("read_screen")
    a("click", ref=a.ref(s, "tabitem", "Advanced"))
    s = a("read_screen", find="Reset")
    a("click", ref=a.ref(s, "button", "Reset counters"))
    expect("reset", "yes")


def dialog(a):
    s = a("read_screen")
    said = a("click", ref=a.ref(s, "button", "Open dialog"))
    if not re.search(r'^e\d+ button "Yes"', said, re.M):
        said = a("read_screen")
    a("click", ref=a.ref(said, "button", "Yes"))
    expect("answer", "Yes")


def slow_load(a):
    s = a("read_screen")
    a("click", ref=a.ref(s, "button", "Load report"))
    a("wait_for", text="Report ready", seconds=15)
    s = a("read_screen", find="Report ready")
    a("click", ref=a.ref(s, "button", "Report ready"))
    expect("report", "opened")


def slider(a):
    s = a("read_screen")
    x, y = a.at(s, "Volume", "slider")
    a("click", x=x, y=y)
    a("key", keys="end")
    expect("volume", "100")


def painted(a):
    picture_needed = a("read_screen", find="circle")
    assert "circle" not in picture_needed.lower().split("window:")[0]
    a("screenshot", small=True)
    s = a("read_screen", find="report.txt")
    x, y = a.at(s, "report.txt")
    # The red square is at (585, 425) in the form and the label's centre at (120, 450), in real pixels.
    scale = float(os.environ.get("BENCH_SCALE", "0"))
    assert scale, "screen scale unknown"
    a("click", x=int(x + (360 + 225 - 120) * scale), y=int(y + (370 + 55 - 450) * scale))
    expect("canvas", "red")


def context_menu(a):
    s = a("read_screen")
    x, y = a.at(s, "report.txt")
    said = a("click", x=x, y=y, button="right")
    s = a("read_screen", find="Duplicate")
    a("click", ref=a.ref(s, "menuitem", "Duplicate"))
    expect("menu", "duplicate")


def scrolled_button(a):
    s = a("read_screen")
    x, y = a.at(s, "Row 1", "button")
    for _ in range(6):
        a("scroll", x=x, y=y, amount=-10)
        s = a("read_screen", find="Row 20")
        if '"Row 20"' in s:
            break
    a("click", ref=a.ref(s, "button", "Row 20"))
    expect("row", "20")


def password_hidden(a):
    s = a("read_screen")
    assert "dummy-secret" not in s, "password text was read"


def stale_ref(a):
    s = a("read_screen")
    save = a.ref(s, "button", "Save")
    a("read_screen", find="Notes")
    a("click", ref=save)
    expect("saves", "1")


def keyboard_only(a):
    """Tab between fields and press space and enter, no mouse."""
    s = a("read_screen")
    a("steps", steps=[{"action": "click", "ref": a.ref(s, "edit", "Name")}, {"action": "type", "text": "Grace\t"},
                      {"action": "key", "keys": "ctrl+a"}])
    expect("name", "Grace")


def many_small_steps(a):
    """Twelve clicks in one call: how long each costs."""
    s = a("read_screen")
    agree = a.ref(s, "checkbox", "I agree")
    a("steps", steps=[{"action": "click", "ref": agree}] * 12)
    expect("agree", "False")


def latency(a):
    """The cheap look-only tools."""
    for _ in range(3):
        a("list_windows")
        a("read_screen", find="Save")
        a("screenshot")
        a("screenshot", small=True)
        a("screenshot", changed=True)


def web_title(a):
    for line in a("list_windows").splitlines():
        if "| bench web|" in line:
            return line
    return ""


def wait_title(a, wanted):
    """The browser updates the window's title a moment after the page does."""
    for _ in range(20):
        seen = web_title(a)
        if wanted in seen:
            return
        time.sleep(0.1)
    raise AssertionError("the page says " + seen)


def web_open(a):
    url = "file:///" + HERE_PAGE.replace("\\", "/")
    for line in a("list_windows").splitlines():
        if "bench web|" in line:
            a("window", id=line.split("|")[0].strip(), do="close")
    a("open", target="brave.exe", arguments='--app="%s"' % url)
    a("wait_for", window="bench web", seconds=20)
    a.reset()


def web_form(a):
    """A page in the browser: a field, a dropdown, a checkbox, a link that reveals a button, a div acting as one."""
    web_open(a)
    s = a("read_screen")
    a("steps", steps=[{"action": "click", "ref": a.ref(s, "edit", "Email")}, {"action": "type", "text": "ada@example.com"},
                      {"action": "click", "ref": a.ref(s, "checkbox", "Accept terms")},
                      {"action": "click", "ref": a.ref(s, "combobox", "Plan")}, {"action": "type", "text": "Bus"},
                      {"action": "key", "keys": "enter"}, {"action": "click", "ref": a.ref(s, "hyperlink", "Show details")}])
    s = a("read_screen", find="Confirm")
    a("click", ref=a.ref(s, "button", "Confirm details"))
    s = a("read_screen", find="Custom")
    a("click", ref=a.ref(s, "button", "Custom control"))
    wait_title(a, "ada@example.com|Business|true|confirmed+custom")


def web_below_fold(a):
    """A button far down a page."""
    web_open(a)
    s = a("read_screen", find="Send feedback")
    if 'button "Send feedback"' not in s:
        x, y = a.at(a("read_screen", find="Bench web page"), "Bench web page")
        for _ in range(8):
            a("scroll", x=x, y=y + 200, amount=-10)
            s = a("read_screen", find="Send feedback")
            if 'button "Send feedback"' in s:
                break
    a("click", ref=a.ref(s, "button", "Send feedback"))
    wait_title(a, "bottom")


def already_open(a):
    """Opening what is already open says so, quickly."""
    begun = time.time()
    said = a("open", target=TARGET)
    assert "already open" in said or "Opened:" in said, said
    assert time.time() - begun < 5, "took %.1fs" % (time.time() - begun)


def by_name(a):
    """Click by name with no read first, including something that appears a moment later."""
    a("click", name="Save")
    expect("saves", "1")
    a("click", name="Load report")
    a("click", name="Report ready")
    expect("report", "opened")
    said = a("click", name="a")
    assert a.error and "controls match" in said, said


def sends_ask_first(a):
    """Enter in a message box asks; a denied message is not sent; what appears is reported."""
    asked = os.path.join(os.path.dirname(EXE), "asked.txt")
    if os.path.exists(asked):
        os.remove(asked)
    a("click", name="Message #test")
    said = a("steps", steps=[{"action": "type", "text": "hello from bench"}, {"action": "key", "keys": "enter"}])
    expect("sent", "hello from bench")
    assert "New on screen" in said and "hello from bench" in said, said
    if "--dev" in sys.argv:
        a("type", text="deny me")
        a("key", keys="enter")
        assert a.error, "the denied message went through"
        expect("sent", "hello from bench")
        with open(asked, encoding="utf-8-sig") as f:
            assert "hello from bench" in f.read(), "was not asked"


def whole_page(a):
    """Text far below the fold and link addresses, without scrolling."""
    web_open(a)
    said = a("read_text", window=web_title(a).split("|")[0].strip())
    assert "Send feedback" in said and "Bench web page" in said, said[:300]
    said = a("read_text", window=web_title(a).split("|")[0].strip(), links=True)
    assert "#details" in said, said


def deliver_and_done(a):
    """A result file with no file permission, and saying the task is over."""
    said = a("write_result", name="..\\..\\bench result", text="one\ntwo")
    path = said.split("Saved: ")[1].strip()
    assert path.endswith(os.path.join("Box Drop", "out", "bench result.txt")), path
    with open(path, encoding="utf-8-sig") as f:
        assert f.read() == "one\ntwo"
    os.remove(path)
    def chimes():
        log = os.path.join(os.path.dirname(EXE), "agent.log")
        with open(log, encoding="utf-8-sig") as f:
            return f.read().count(" chime")
    before = chimes() if "--dev" in sys.argv else 0
    a("done", message="bench finished")
    assert not a.error
    a("done", message="bench finished again")
    if "--dev" in sys.argv:
        assert chimes() == before + 1, "a repeated done chimed again"


def direct_tools(a):
    """One call each: switches, apps, a download, and a page read on opening."""
    said = a("settings", page="privacy-general")
    assert ": on" in said or ": off" in said, said
    said = a("apps", do="list", name="Libre")
    said_dl = a("download", url="https://www.gstatic.com/webp/gallery/1.jpg", name="bench.jpg")
    assert "Saved:" in said_dl, said_dl
    a("download", url="https://example.com/x.exe")
    assert a.error, "a program was downloaded with Commands off"
    said = a("open", target="brave.exe", arguments='--app="file:///%s"' % HERE_PAGE.replace("\\", "/"), read=True)
    assert "Bench web page" in said and "Send feedback" in said, said[:400]


def nine_clicks(a):
    """Nine separate clicks by ref, then nine by position: what one click costs."""
    s = a("read_screen")
    agree = a.ref(s, "checkbox", "I agree")
    x, y = a.at(s, "I agree", "checkbox")
    for label, how in (("by ref", {"ref": agree}), ("by position", {"x": x, "y": y})):
        begun = time.time()
        for _ in range(9):
            a("click", **how)
        print("                 9 clicks %s: %.2fs" % (label, time.time() - begun), flush=True)
    expect("agree", "False")


def form_tools(a):
    """A whole form in one call, typing straight into a named field, and waiting for something to go."""
    a("fill", fields=[{"name": "Name", "text": "Ada"}, {"name": "Notes", "text": "first"}], submit="Save")
    expect("name", "Ada"); expect("notes", "first"); expect("saves", "1")
    a("type", name="Name", text="Grace Hopper", clear=True)
    expect("name", "Grace Hopper")
    a("click", name="Open dialog")
    a("click", name="Yes")
    a("wait_for", window="Question", gone=True, seconds=10)
    assert not a.error
    s = a("read_screen")
    assert re.search(r'slider "Volume".*\(0 of 100\)', s), "no range shown"


def extras(a):
    """Scroll by name, a held key, punctuation keys, and type with enter."""
    a("scroll", name="Items", amount=-10)
    assert not a.error and "Item 1\"" not in a("read_screen", find="Item 1"), "the list did not scroll"
    a("click", name="I agree", keys="shift")
    assert not a.error
    expect("agree", "True")
    a("key", keys="ctrl+-")
    assert not a.error
    a("type", name="Message #test", text="sent in one call", enter=True)
    expect("sent", "sent in one call")


def gates(a):
    """With Commands and files off: no way round it through open, and no switch changed without naming the page."""
    for bad in ({"target": "python.exe", "arguments": "-c 1"}, {"target": "explorer.exe", "arguments": "cmd.exe"},
                {"target": r"C:\Users\Someone\Downloads\setup.exe"}):
        a("open", **bad)
        assert a.error, "opened %r" % bad
    a("settings", off=["Advertising"])
    assert a.error, "switches changed with no page named"


def read_pixels(a):
    """Text that exists only as pixels is read, with where to click it."""
    said = a("read_picture", find="report|Open dialog")
    assert "report" in said and "Open dialog" in said, said
    x, y = map(int, re.search(r"Open dialog @ (\d+),(\d+)", said).groups())
    a("click", x=x, y=y)
    assert "Question" in a("list_windows"), "the place it gave did not open the dialog"


def frozen(a):
    """A program that stops answering is marked, and can be ended after asking."""
    a("open", target=TARGET, arguments="freeze")
    time.sleep(3)
    listed = a("list_windows")
    window = re.search(r"(\d+) \| target \| Frozen bench", listed).group(1)
    a("click", x=int(450 * float(os.environ["BENCH_SCALE"])), y=int(300 * float(os.environ["BENCH_SCALE"])))
    time.sleep(6)
    listed = a("list_windows")
    assert "not responding" in listed.lower(), listed
    window = re.search(r"(\d+) \| \w+ \| Frozen bench", listed).group(1)
    said = a("window", id=window, do="end")
    assert not a.error and "Ended target" in said, said
    assert "Frozen bench" not in a("list_windows"), "still there"


def game_words(a):
    """Words that are only pixels: clicked by name, waited for, and a colour waited for."""
    a("open", target=TARGET, arguments="game")
    time.sleep(1)
    said = a("click", name="start new game")
    assert not a.error, said
    expect("game", "started")
    said = a("wait_for", seen="Loading finished", seconds=10)
    assert not a.error, said
    said = a("steps", steps=[{"action": "wait_for", "seen": "no such words|Quit to desktop", "window": "Box game", "seconds": 5}, {"action": "read_picture", "window": "Box game", "find": "Start"}])
    assert "Seen: Quit to desktop" in said and "Loading finished" in said and "Start new game @" in said, said
    scale = float(os.environ["BENCH_SCALE"])
    corner = re.search(r"Box game \| (\d+),(\d+),(\d+),(\d+)", a("list_windows"))
    x, y, w, h = map(int, corner.groups())
    border = (w - 600 * scale) / 2
    said = a("wait_for", color="#00FF00", x=int(x + border + 490 * scale), y=int(y + h - border - 110 * scale), seconds=5)
    assert not a.error, said
    a("wait_for", seen="no such words", seconds=2)
    assert a.error, "waiting for words that never come did not give up"
    a("click", name="Nothing Like This")
    assert a.error
    for line in a("list_windows").splitlines():
        if "Box game" in line:
            a("window", id=line.split("|")[0].strip(), do="close", screenshot=False)


def answer(choice, typed, shots):
    """Waits for the question window on your desktop and answers it."""
    import ctypes
    from ctypes import wintypes
    user = ctypes.windll.user32
    Proc = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)

    def text(window):
        said = ctypes.create_unicode_buffer(600)
        user.GetWindowTextW(window, said, 600)
        return said.value

    def each(enumerate_, *parent):
        found = []
        enumerate_(*parent, Proc(lambda w, _: found.append(w) or True), 0)
        return found

    for _ in range(100):
        time.sleep(0.2)
        for window in each(user.EnumWindows):
            if text(window) != "Box asks" or not user.IsWindowVisible(window):
                continue
            inside = each(user.EnumChildWindows, window)
            shots.append(" / ".join(t for t in map(text, inside) if t))
            time.sleep(0.5)
            if typed:
                for child in inside:
                    name = ctypes.create_unicode_buffer(100)
                    user.GetClassNameW(child, name, 100)
                    if ".EDIT." in name.value.upper():
                        user.SendMessageW(child, 0x000C, 0, ctypes.c_wchar_p(typed))   # WM_SETTEXT
            for child in inside:
                if text(child) == choice:
                    user.PostMessageW(child, 0x00F5, 0, 0)
                    return
    shots.append("no question appeared")


def asks_you(a):
    """The question reaches your desktop and your answer reaches the agent."""
    for choices, press_, typed, wanted in ((["Red", "Blue"], "Blue", "", "Blue"), (None, "Send", "forty two", "forty two")):
        shots = []
        clicker = threading.Thread(target=answer, args=(press_, typed, shots))
        clicker.start()
        arguments = {"question": "Which one?"}
        if choices:
            arguments["choices"] = choices
        said = a("ask_user", **arguments)
        clicker.join()
        assert "The user answered: " + wanted in said, said + " / " + str(shots)
        assert "Never type a password" in shots[0], shots[0]


def notes_and_notices(a):
    """A note is kept and comes back when the program is opened; notifications can be read."""
    a("notes", app="target", add="the Save button is bottom left")
    assert "bottom left" in a("notes", app="target.exe")
    assert "target" in a("notes")
    said = a("open", target=TARGET, arguments="game")
    assert "Your notes on target" in said and "bottom left" in said, said
    said = a("notifications", find="zzz-nothing")
    assert not a.error and "No matching notifications" in said or "no notifications" in said, said
    for line in a("list_windows").splitlines():
        if "Box game" in line:
            a("window", id=line.split("|")[0].strip(), do="close", screenshot=False)


def first_run_demo(a):
    """The walkthrough's last step: Box opens Notepad and types there by itself."""
    ran = subprocess.run([EXE, "demo"], capture_output=True, text=True, timeout=90)
    assert ran.returncode == 0 and "all set" in ran.stdout, ran.stdout
    listed = a("list_windows")
    assert "Notepad" in listed or "notepad" in listed.lower(), listed
    for line in listed.splitlines():
        if "notepad" in line.lower():
            a("window", id=line.split("|")[0].strip(), do="close", screenshot=False)


def newcomer(a):
    """status says what is allowed; keys can be held; a late word times out saying what was there instead."""
    said = a("status")
    assert "Commands and files: off" in said and "older version" not in said and "Screen " in said, said
    a("click", name="Notes")
    a("key", keys="x", hold=700)
    assert not a.error and state().get("notes", "").startswith("x"), state().get("notes")
    said = a("wait_for", seen="words that never come", seconds=2)
    assert a.error and "Words showing now" in said, said
    said = a("key", keys="escape")
    assert not a.error, said


def scripts(a):
    """A task saved once and run again in one call, with if, repeat, check and a blank to fill."""
    steps = [
        {"action": "open", "target": TARGET, "arguments": "game"},
        {"action": "wait_for", "seen": "Quit to desktop", "seconds": 8},
        {"action": "if", "test": {"seen": "no such words"}, "then": [{"action": "stop", "message": "wrong branch"}], "else": [{"action": "click", "name": "Start new game"}]},
        {"action": "repeat", "times": 30, "until": {"seen": "Loading finished"}, "steps": [{"action": "wait_for", "loaded": True, "seconds": 2}]},
        {"action": "check", "test": {"seen": "{wanted}"}, "message": "the game did not load"},
        {"action": "stop", "message": "loaded"},
    ]
    said = a("script", do="save", name="start game", about="starts the test game", steps=steps)
    assert "with: wanted" in said, said
    assert "start game" in a("script", do="list")
    said = a("script", do="run", name="start game", **{"with": {"wanted": "Loading finished"}})
    assert not a.error and "loaded" in said and "wrong branch" not in said, said
    expect("game", "started")
    said = a("script", do="run", name="start game", **{"with": {"wanted": "never there"}})
    assert a.error and "check at step 5 failed: the game did not load" in said, said
    assert "never hold passwords" in a("script", do="save", name="bad", steps=[{"action": "type", "name": "Password", "text": "abc"}])
    for line in a("list_windows").splitlines():
        if "Box game" in line:
            a("window", id=line.split("|")[0].strip(), do="close", screenshot=False)


def pictures(a):
    """A piece of the screen is saved, found again, clicked and waited for."""
    s = a("read_screen")
    x, y = a.at(s, "report.txt")
    scale = float(os.environ["BENCH_SCALE"])
    # the red square painted on the form, from the label's centre
    rx, ry = int(x + (360 + 225 - 120) * scale), int(y + (370 + 55 - 450) * scale)
    size = int(70 * scale)
    said = a("picture", do="save", name="red square", x=rx - size // 2, y=ry - size // 2, width=size, height=size)
    assert not a.error, said
    said = a("read_picture", pictures=["red square"])
    found = re.findall(r"red square @ (\d+),(\d+)", said)
    assert len(found) == 1 and abs(int(found[0][0]) - rx) < 4 and abs(int(found[0][1]) - ry) < 4, said
    said = a("wait_for", picture="red square", seconds=5)
    assert not a.error, said
    said = a("click", picture="red square")
    assert not a.error, said
    expect("canvas", "red")
    a("picture", do="save", name="blank", x=int(x), y=int(y) - 60, width=10, height=10)
    assert a.error, "a plain patch was accepted"


def stale_click(a):
    """A click by position is refused when a window has turned up there since the last look."""
    a("open", target=TARGET, arguments="late")
    s = a("read_screen", window="Box bench")
    x, y = a.at(s, "Save")
    time.sleep(7)
    said = a("click", x=x, y=y)
    assert a.error and "since you last looked" in said and "Box surprise" in said, said
    assert state().get("surprise") is None, "the click went through"
    a("click", x=x, y=y)
    assert not a.error, "a second click, now informed, is refused too"
    for line in a("list_windows").splitlines():
        if "Box surprise" in line:
            a("window", id=line.split("|")[0].strip(), do="close", screenshot=False)


def hearing(a):
    """Sound is noticed, saved, waited for, and so is quiet."""
    a("open", target=TARGET, arguments="beep")
    said = a("wait_for", sound=True, seconds=8)
    assert not a.error and "playing" in said, said
    said = a("listen", seconds=2, save="bench-tone")
    assert "Sound was playing" in said and "bench-tone.wav" in said, said
    said = a("wait_for", sound=True, gone=True, seconds=20)
    assert not a.error and "quiet" in said, said
    assert "Nothing was playing" in a("listen", seconds=1)
    os.remove(os.path.join(os.environ["PUBLIC"], "Documents", "Box Drop", "out", "bench-tone.wav"))
    for line in a("list_windows").splitlines():
        if "Box beep" in line:
            a("window", id=line.split("|")[0].strip(), do="close", screenshot=False)


def close(a, title):
    for line in a("list_windows").splitlines():
        if title in line:
            a("window", id=line.split("|")[0].strip(), do="close", screenshot=False)


def learning(a):
    """A task done by hand is saved without retyping, offered when its program opens, checked, counted and mended."""
    a("script", do="delete", name="learned game")
    a("open", target=TARGET, arguments="game")
    a("click", name="Start new game")
    a("wait_for", seen="Loading finished", seconds=10)
    said = a("script", do="save", name="learned game", about="starts the game", success={"seen": "Loading finished"}, **{"from": "3"})
    assert "3 steps" in said, said
    close(a, "Box game")
    said = a("script", do="run", name="learned game")
    assert not a.error, said
    close(a, "Box game")
    said = a("open", target=TARGET, arguments="game")
    assert "Saved scripts for target" in said and "learned game" in said and "worked 1 of 1" in said, said
    close(a, "Box game")
    a("script", do="fix", name="learned game", step=2, steps=[{"action": "click", "name": "No Such Button"}])
    said = a("script", do="run", name="learned game")
    assert a.error and "step 2" in said and "do: fix" in said, said
    close(a, "Box game")
    a("script", do="fix", name="learned game", step=2, steps=[{"action": "click", "name": "Quit to desktop"}])
    a("script", do="fix", name="learned game", step=3, steps=[{"action": "wait_for", "window": "Box game"}])
    said = a("script", do="run", name="learned game")
    assert a.error and "success check" in said, said
    assert "FAILED the last 2 times" in a("script", do="list")
    close(a, "Box game")
    a("script", do="fix", name="learned game", step=2, steps=[{"action": "click", "name": "Start new game"}])
    a("script", do="fix", name="learned game", step=3, steps=[{"action": "wait_for", "seen": "Loading finished", "seconds": 10}])
    said = a("script", do="run", name="learned game")
    assert not a.error, said
    close(a, "Box game")
    a("script", do="delete", name="learned game")


def learned_safely(a):
    """A click by ref is saved by the control's name, and what was typed into a password box is not saved at all."""
    s = a("read_screen")
    a("click", ref=a.ref(s, "button", "Save"))
    a("click", ref=a.ref(s, "edit", "password field"))
    a("type", text="hunter2")
    a("script", do="save", name="learned form", **{"from": "3"})
    said = a("script", do="show", name="learned form")
    assert '"Save"' in said and "hunter2" not in said and "Have the user type the password" in said, said
    a("script", do="delete", name="learned form")


def changed_content(a):
    """The window stays put but what is at the spot changes after the agent looked: the click is refused once."""
    a("open", target=TARGET, arguments="shift")
    time.sleep(1)
    a("screenshot")
    s = a("read_screen", window="Box shift")
    x, y = a.at(s, "Keep the file")
    a("screenshot")
    time.sleep(5)
    said = a("click", x=x, y=y)
    assert a.error and "has changed since you last looked" in said, said
    assert state().get("shift") is None, "the click went through"
    a("screenshot")
    a("click", x=x, y=y)
    assert not a.error, said
    expect("shift", "Erase the file")
    close(a, "Box shift")


def nowhere_to_type(a):
    """Typing into a window with no text box says so."""
    a("open", target=TARGET, arguments="beep")
    said = a("type", text="lost words")
    assert not a.error and "click the field" in said, said
    close(a, "Box beep")
    a("click", name="Secret")
    s = a("read_screen")
    a("click", ref=a.ref(s, "edit", "password field"))
    said = a("type", text="x")
    assert "click the field" not in said, said


def watching(a):
    """Rules react on their own: a window that turns up is noticed, a word that appears there is clicked, and a
    stop step ends the watch. Fixed places are read one by one."""
    close(a, "Box surprise")   # one left by a run that failed would be the one found
    a("open", target=TARGET, arguments="late")
    s = a("read_screen", window="Box bench")
    x, y = a.at(s, "Save")
    area = {"x": 40, "y": 90, "width": 900, "height": 540}   # below the title, which holds the word too
    rules = [
        {"when": {"window": "Box surprise"}, "steps": [
            {"action": "wait_for", "loaded": True, "seconds": 3},
            {"action": "click", "word": "Surprise", "in": area},
            {"action": "stop"}]},
    ]
    said = a("watch", do="start", name="bench surprise", rules=rules, seconds=40)
    assert not a.error and "Watching" in said, said
    for _ in range(30):
        time.sleep(1)
        said = a("watch", do="status")
        if said.startswith("Ended"):
            break
    assert "a stop step" in said and "rules fired: 1: 1" in said, said
    time.sleep(1)
    expect("surprise", "clicked")
    assert "bench surprise" in a("watch", do="list")
    close(a, "Box surprise")   # it covers the form
    time.sleep(0.5)
    said = a("read_picture", cells=[[x - 24, y - 11, 48, 22]])
    assert "Save" in said, said
    said = a("watch", do="start", rules=[{"when": {"seen": "no such words"}, "steps": [{"action": "stop"}]}], seconds=60)
    assert not a.error, said
    said = a("watch", do="stop")
    assert said.startswith("Ended (stopped)"), said
    os.remove(os.path.join(os.path.dirname(EXE), "scripts", "watch", "bench surprise.json"))
    close(a, "Box surprise")


def press(button, shots):
    """Waits for Box's Allow/Deny window on your desktop and presses one of its buttons."""
    import ctypes
    from ctypes import wintypes
    user = ctypes.windll.user32
    Proc = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)

    def text(window):
        said = ctypes.create_unicode_buffer(600)
        user.GetWindowTextW(window, said, 600)
        return said.value

    def children(parent):
        found = []
        user.EnumChildWindows(parent, Proc(lambda w, _: found.append(w) or True), 0)
        return found

    for _ in range(100):
        time.sleep(0.2)
        windows = []
        user.EnumWindows(Proc(lambda w, _: windows.append(w) or True), 0)
        for window in windows:
            if text(window) != "Box" or not user.IsWindowVisible(window):
                continue
            inside = {text(c): c for c in children(window)}
            if "Allow" in inside and "Deny" in inside:
                shots.append(" / ".join(t for t in inside if t))
                time.sleep(0.4)
                user.PostMessageW(inside[button], 0x00F5, 0, 0)   # BM_CLICK
                return
    shots.append("no window appeared")


def real_popups(a):
    """A risky click and a message send raise the real window; Deny stops them and Allow lets them through."""
    def answered(button, *call, **arguments):
        shots = []
        clicker = threading.Thread(target=press, args=(button, shots))
        clicker.start()
        a(*call, **arguments)
        clicker.join()
        print("                 popup said: %s -> pressed %s" % (shots[0][:150].replace("\n", " "), button), flush=True)
        assert "Allow it?" in shots[0], shots[0]

    answered("Deny", "click", name="Delete all")
    assert a.error and state().get("deleted") is None, "Deny did not stop the delete"
    answered("Allow", "click", name="Delete all")
    expect("deleted", "yes")
    a("click", name="Message #test")
    a("type", text="asked first")
    answered("Deny", "key", keys="enter")
    assert a.error and state().get("sent") is None, "Deny did not stop the message"
    answered("Allow", "key", keys="enter")
    expect("sent", "asked first")


TASKS = [watching, nowhere_to_type, learning, learned_safely, changed_content, stale_click, hearing, scripts, pictures, newcomer, game_words, asks_you, notes_and_notices, first_run_demo, read_pixels, frozen, gates, extras, form_tools, nine_clicks, direct_tools, whole_page, deliver_and_done, by_name, sends_ask_first, already_open, web_form, web_below_fold, keyboard_only, many_small_steps, latency, fill_form, typing, dropdown, long_list, tab_page, dialog, slow_load, slider, painted, context_menu,
         scrolled_button, password_hidden, stale_ref]


def main(names):
    subprocess.run(["taskkill", "/F", "/IM", "target.exe"], capture_output=True)
    time.sleep(0.3)
    if "--dev" not in names and os.path.exists(EXE):
        newest = max(os.path.getmtime(os.path.join(ROOT, n)) for n in os.listdir(ROOT) if n.endswith(".cs"))
        if newest > os.path.getmtime(EXE):
            sys.exit("Box.exe is older than the sources: run build.cmd (or use --dev)")
    popups = "--popups" in names
    if popups:
        names = [n for n in names if n != "--popups"] + ["real_popups"]
        os.environ["BOX_REAL_ASK"] = "1"
        TASKS.append(real_popups)
    build()
    if "--dev" in names:
        names = [n for n in names if n != "--dev"]
        dev()
    a = Agent()
    size = a("screenshot", small=True)
    start(a)
    # screenshot pixels per real pixel, from where the window says it is
    listed = a("list_windows")
    width = int(re.search(r"\| Box bench \| \d+,\d+,(\d+),", listed).group(1))
    os.environ["BENCH_SCALE"] = str(width / 916.0)
    results = []
    for task in TASKS:
        if names and task.__name__ not in names:
            continue
        try:
            start(a)
            a.reset()
            begun = time.time()
            task(a)
            outcome = "ok"
        except Exception as e:  # a failure is a finding, not a reason to stop
            outcome = "FAIL " + str(e)[:1800]
        results.append((task.__name__, outcome, round(time.time() - begun, 1), a.calls, a.tokens))
        print("%-16s %6.1fs %3d calls %6d tokens  %s" % (task.__name__, results[-1][2], a.calls, a.tokens, outcome), flush=True)
        slowest = sorted(a.log, key=lambda r: -r[1])[:3]
        if task.__name__ == "latency":
            by_tool = {}
            for tool, took, cost, _ in a.log:
                by_tool.setdefault(tool, []).append((took, cost))
            for tool, seen in by_tool.items():
                print("                 %s: %.2fs, %d tokens" % (tool, sum(t for t, _ in seen) / len(seen), sum(c for _, c in seen) / len(seen)))
        print("                 slowest: " + ", ".join("%s %.2fs" % (t, s) for t, s, _, _ in slowest))
    print("TOTAL %.1fs %d calls %d tokens, %d of %d passed" % (
        sum(r[2] for r in results), sum(r[3] for r in results), sum(r[4] for r in results),
        sum(r[1] == "ok" for r in results), len(results)))
    json.dump(results, open(os.path.join(HERE, "last.json"), "w"))
    # the test host is not left behind; its helper inside Box then leaves by itself
    subprocess.run(["taskkill", "/F", "/IM", "boxdevhost.exe"], capture_output=True)
    if any(r[1] != "ok" for r in results):
        sys.exit(1)


if __name__ == "__main__":
    main(sys.argv[1:])
