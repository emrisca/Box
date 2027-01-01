"""Releases Box on GitHub: GitHub builds a draft, this checks its download, then publishes it.

    python release.py --check    run every check, change nothing on GitHub
    python release.py            check, push, tag, wait for the draft, verify its download and publish

Before: set the version in Version.cs, write releases/v<version>.md, commit, and have Box running with
Agent mode on (the agent tests run inside it). See RELEASING.md.
"""
import hashlib, json, os, re, shutil, subprocess, sys, tempfile, time, zipfile

ROOT = os.path.dirname(os.path.abspath(__file__))
# The installed GitHub CLI first: a copy bundled inside another app may not be runnable by git.
GH = r"C:\Program Files\GitHub CLI\gh.exe"
if not os.path.exists(GH):
    GH = shutil.which("gh") or "gh"
problems = []


def run(*command, check=True):
    done = subprocess.run(command, cwd=ROOT, capture_output=True, text=True, encoding="utf-8", errors="replace",
                          env=dict(os.environ, GIT_TERMINAL_PROMPT="0"))
    if check and done.returncode:
        sys.exit("FAILED: %s\n%s%s" % (" ".join(command), done.stdout[-3000:], done.stderr[-3000:]))
    return done


def git(*args, **kw):
    return run("git", *args, **kw).stdout.strip()


def push(ref):
    helper = '!"%s" auth git-credential' % GH.replace("\\", "/")
    run("git", "-c", "credential.helper=", "-c", "credential.helper=" + helper, "push", "origin", ref)


def check(ok, what):
    print(("  ok   " if ok else "  NO   ") + what, flush=True)
    if not ok:
        problems.append(what)


def read(*path):
    with open(os.path.join(ROOT, *path), encoding="utf-8-sig") as f:
        return f.read()


def checks(version):
    tag = "v" + version
    print("Checking " + tag)
    git("fetch", "--quiet", "--tags", "origin")
    check(git("branch", "--show-current") == "main", "on the main branch")
    check(git("status", "--porcelain") == "", "everything is committed")
    check(git("rev-list", "--count", "HEAD..origin/main") == "0", "not behind GitHub")
    check(git("tag", "--list", tag) == "", tag + " is not used yet (otherwise raise the version in Version.cs)")
    check(all(n == version + ".0" for n in re.findall(r'Assembly(?:File)?Version\("([^"]+)"', read("Version.cs"))),
          "the numbers in Version.cs agree")
    notes = os.path.join(ROOT, "releases", tag + ".md")
    check(os.path.exists(notes) and len(read("releases", tag + ".md").strip()) > 100, "release notes in releases/%s.md" % tag)

    stray = [f for f in git("ls-files").splitlines() if re.search(r"__pycache__|\.(pyc|log|exe|state)$|(^|/)dist/", f)]
    check(not stray, "no build output or logs in the repo" + (": " + ", ".join(stray) if stray else ""))
    # only what is about to become public: every new line in every commit GitHub does not have yet, and who wrote them
    span = "origin/main..HEAD"
    added = "\n".join(l for l in git("log", "-p", "--no-color", "--format=", span, "--", ".", ":!*.png", ":!*.wav").splitlines()
                      if l.startswith("+"))
    private = [r"-----BEGIN [A-Z ]*PRIVATE KEY", r"\bgh[pousr]_[A-Za-z0-9]{20,}", r"\bsk-[A-Za-z0-9_-]{20,}", r"\.ts\.net\b",
               re.escape("Users\\" + os.environ.get("USERNAME", "?")) + r"\b"]
    found = [m.group(0) for p in private for m in [re.search(p, added, re.I)] if m]
    check(not found, "nothing private in the new commits" + (": " + ", ".join(found) if found else ""))
    emails = [e for e in set(git("log", "--format=%ae%n%ce", span).split()) if not e.endswith("noreply.github.com")]
    check(not emails, "commits use the GitHub noreply address" + (": " + ", ".join(emails) if emails else ""))

    # An open Box locks its file: a running program can be moved aside, not overwritten.
    exe = os.path.join(ROOT, "Box.exe")
    old = os.path.join(tempfile.gettempdir(), "Box.old%d.exe" % time.time())
    if os.path.exists(exe):
        shutil.move(exe, old)
    built = run("cmd", "/c", os.path.join(ROOT, "build.cmd"), check=False)
    if not os.path.exists(exe) and os.path.exists(old):
        shutil.copy2(old, exe)
    check(built.returncode == 0, "Box builds" + ("" if built.returncode == 0 else ": " + built.stdout[-600:]))
    if built.returncode == 0:
        packed = run("powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "package.ps1", check=False)
        check(packed.returncode == 0, "the zip can be made and its links work" + ("" if packed.returncode == 0 else ": " + packed.stderr[:400]))
        checked = subprocess.run([sys.executable, os.path.join("tests", "check.py"), "--ui"], cwd=ROOT, capture_output=True, text=True, errors="replace", timeout=300)
        check(checked.returncode == 0, "rules and windows: " + " ".join(checked.stdout.split())[-400:])
        print("  ...  agent tests in Box (a few minutes)", flush=True)
        try:
            tests = subprocess.run([sys.executable, os.path.join("tests", "bench.py"), "--dev"], cwd=ROOT, capture_output=True,
                                   text=True, errors="replace", timeout=600)
            summary = [l for l in tests.stdout.splitlines() if "FAIL" in l or l.startswith("TOTAL")]
            check(tests.returncode == 0, "agent tests: " + ("; ".join(summary) or "did not run. Is Box started, with Agent mode on?"))
        except subprocess.TimeoutExpired:
            check(False, "agent tests finished within 10 minutes")
        finally:
            run("taskkill", "/F", "/IM", "boxdevhost.exe", check=False)


def wait_for_build(ref, sha):
    for _ in range(30):
        found = json.loads(run(GH, "run", "list", "--branch", ref, "--commit", sha, "--limit", "1", "--json", "databaseId").stdout)
        if found:
            break
        time.sleep(5)
    else:
        sys.exit("GitHub did not start a build for " + ref)
    number = str(found[0]["databaseId"])
    print("  waiting for the GitHub build of " + ref, flush=True)
    if run(GH, "run", "watch", number, "--exit-status", check=False).returncode:
        sys.exit("The build failed: %s run view %s --log-failed" % (GH, number))


def verify(tag, version):
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as folder:
        run(GH, "release", "download", tag, "--dir", folder)
        name = "Box-%s.zip" % tag
        with open(os.path.join(folder, name), "rb") as f:
            digest = hashlib.sha256(f.read()).hexdigest()
        with open(os.path.join(folder, name + ".sha256"), encoding="utf-8") as f:
            if f.read().split()[0] != digest:
                sys.exit("The checksum of the download does not match")
        with zipfile.ZipFile(os.path.join(folder, name)) as z:
            z.extractall(os.path.join(folder, "x"))
        exe = os.path.join(folder, "x", "Box.exe")
        said = run("powershell", "-NoProfile", "-Command", "(Get-Item '%s').VersionInfo.ProductVersion" % exe).stdout.strip()
        if said != version:
            sys.exit("The downloaded Box.exe says version %s" % said)
        # does nothing outside a second desktop: this only proves that it loads
        if subprocess.run([exe, "sound", "auto"], timeout=30).returncode:
            sys.exit("The downloaded Box.exe did not start")
    print("  ok   the download has the right checksum and version, and starts")


def main():
    version = re.search(r'AssemblyInformationalVersion\("([^"]+)"\)', read("Version.cs")).group(1)
    tag = "v" + version
    checks(version)
    if problems:
        sys.exit("\nNot released. %d to fix:\n- %s" % (len(problems), "\n- ".join(problems)))
    if "--check" in sys.argv:
        print("\nAll checks passed. Run without --check to make the draft.")
        return
    sha = git("rev-parse", "HEAD")
    push("main")
    wait_for_build("main", sha)
    git("tag", "-a", tag, "-m", "Box " + tag)
    push(tag)
    wait_for_build(tag, sha)
    verify(tag, version)
    url = json.loads(run(GH, "release", "view", tag, "--json", "url").stdout)["url"]
    run(GH, "release", "edit", tag, "--draft=false", "--latest")
    url = json.loads(run(GH, "release", "view", tag, "--json", "url").stdout)["url"]
    print("\nPublished: " + url)


if __name__ == "__main__":
    unknown = [a for a in sys.argv[1:] if a != "--check"]
    if unknown:
        sys.exit(__doc__)
    main()
