# Working on this repository

Jellyfin plugin (C#, `Jellyfin.Plugin.AccountRequests/`) that lets people request an account from the sign-in page and lets an administrator approve or deny each request in the Dashboard. Targets **Jellyfin 12 / .NET 10 only**. See README.md for setup and behaviour.

## Test builds before pull requests

The maintainer installs and tests every plugin change on their own Jellyfin server **before** a pull request is opened:

1. Commit the change and push the working branch. **Don't open a PR yet.**
2. Build a test zip (below) and send it to the maintainer as a file. Say:
   - the version number
   - what changed and what to test
   - how to install it
3. If sending a file isn't possible, give them the link to the branch's `Build` workflow run instead. The same build is under **Artifacts** there as `account-requests_<version>`.
4. Open the PR only after the maintainer confirms the build works. If they report a problem, fix it on the same branch and repeat.

Changes that can't affect the DLL (docs only, for example) don't need a test build. Say so and open the PR directly.

### Version numbers

Test builds are numbered `<latest release>.<100 + commit count>`, e.g. `1.0.3.123` (`0.1.0.<n>` before the first release). CI uses the same rule, so a commit gets the same number wherever it's built.
- It's newer than the installed release, so Jellyfin loads the test build.
- It's older than the next release, which replaces it automatically.

### Building the test zip

The plugin targets .NET 10. Install the SDK with `apt-get install -y dotnet-sdk-10.0` if `dotnet --list-sdks` doesn't show 10.x.

```sh
latest=$(git describe --tags --abbrev=0 --match 'v[0-9]*' 2>/dev/null || echo v0.1.0); latest=${latest#v}
IFS=. read -r a b c _ <<< "$latest"
V="$a.$b.$c.$((100 + $(git rev-list --count HEAD)))"
dotnet publish Jellyfin.Plugin.AccountRequests/Jellyfin.Plugin.AccountRequests.csproj -c Release -o <scratch>/dist \
  -p:AssemblyVersion=$V -p:FileVersion=$V
(cd <scratch>/dist && zip -X <scratch>/account-requests_$V-test.zip Jellyfin.Plugin.AccountRequests.dll)
```

Build into a scratch folder, not the repository, and send the zip from a folder the maintainer can open.

To install a test build by hand:
1. Stop Jellyfin.
2. Unzip it so `Jellyfin.Plugin.AccountRequests.dll` sits in `plugins/Account Requests_<version>/`.
3. Start Jellyfin and check that Dashboard → Plugins shows that version.

## Testing

- "Send emails with: Email Hub" (`UseEmailHub`, off by default) hands only the message to the Email Hub plugin through `Services/EmailHubBridge.cs`, which finds its `HubApi` class by reflection. Its names and signatures must match that class. While Email Hub isn't ready, this plugin's own mail server is used. The file is the same in Account Requests and Password Reset.
- Everything can be tested end to end in Docker: `jellyfin/jellyfin:latest` (12.x) with the DLL in `/config/plugins/AccountRequests_<v>/`, `seerr/seerr` (its config folder must be owned by uid 1000), and `axllent/mailpit` as the SMTP server (port 1025, no TLS; web UI on 8025). Seerr's first-run setup can be done with `POST /api/v1/auth/jellyfin` and `POST /api/v1/settings/initialize`.
- The admin page lives inside the Jellyfin dashboard, so drive it with Playwright after signing in at `/web/#/login`.
- Jellyfin's sign-in page opens login-disclaimer links in a new tab.
- Turnstile: `ACCOUNTREQUESTS_TEST_TURNSTILE_URL` points the server-side check at a fake siteverify. Cloudflare's test keys (site `1x00000000000000000000AA`, secret `1x0000000000000000000000000000000AA`, token `XXXX.DUMMY.TOKEN.XXXX`) work against the real service. Where challenges.cloudflare.com is blocked, stub `api.js` in Playwright with `page.route`.

## Betas

- Pushing to the `beta` branch publishes a pre-release `beta-<version>` and adds it to `manifest-beta.json` on main, which the KyleRobi Beta catalog lists. Use this instead of sending test zips. Ask the maintainer before pushing `beta`.

## Releases

- Versions below 1.0.0 (v0.x) are beta releases, listed in the KyleRobi Beta catalog. v1.0.0 is the first production release, so it always updates beta installs.

- Releases happen after the PR is merged, from the latest `main`. Claude publishes them with the **Publish release** button, but only after asking the maintainer and getting a yes each time:
  `gh api -X POST repos/kylerobi/jellyfin-plugin-account-requests/actions/workflows/build.yml/dispatches -f ref=main -f 'inputs[release_version]=X.Y.Z' -f 'inputs[changelog]=What changed, for people updating'`
  (or Actions → Build → Run workflow on `main`). The workflow creates the `vX.Y.Z` tag and release, then updates `manifest.json`. The maintainer can still release by creating a `vX.Y.Z` tag on GitHub.
- Don't delete or recreate a release after the workflow has run: the zip is attached to the original release, so a recreated one has no download and Jellyfin fails to install it.
- The release job refuses tags that aren't the latest commit on `main`, checks the uploaded zip, then commits the new version to `manifest.json` on `main`. Never edit `manifest.json` by hand except to remove a broken entry or reword a version's `changelog`.
- A release's version can't be reused. If a release goes wrong, release the next version.

## Changelogs

Jellyfin shows each version's `changelog` in its plugin catalog, so people can see why they should update. Write it for them: what changed or got fixed, in plain words, not how the code changed.
- **Release:** pass `inputs[changelog]` to the Publish release button. Left blank, `scripts/changelog.py` lists the commits since the last release that changed the plugin's source (docs, workflow and manifest commits are left out).
- **Beta:** the commits on `beta` that aren't on `main` yet are listed the same way.
- A commit whose subject doesn't suit users can carry its own text as one or more `Changelog: ...` lines in its message; `Changelog: none` leaves it out.

## Tabs and Menus notice

The settings page starts with a notice that asks for the Tabs and Menus plugin (`needsTabsAndMenus`). Every plugin of the catalog has the same block; its source is `docs/needs-tabs-and-menus.html` in jellyfin-plugin-tabs-and-menus. Change it there first, then copy it.
