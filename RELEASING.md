# Releasing Box

1. Set the new version in `Version.cs` (all three lines). New features move 0.2 to 0.3; fixes only move 0.2.0 to 0.2.1.
2. Write `releases/v<version>.md` for the people who use Box: what is new, how to update, what to know.
3. Commit. Start Box with Agent mode on.
4. Run `python release.py --check`, then `python release.py`.
The script publishes the release after it has checked the download. That is what makes Box tell users there is a newer version.

The script stops before touching GitHub if anything is uncommitted, private or broken, or an agent test fails.
The agent tests run on this PC because GitHub's build machines have no Box desktop.

If something fails after the tag was pushed, delete the release and the tag, fix it and run again:
`gh release delete v<version> --yes`, `git push origin :v<version>`, `git tag -d v<version>`.
