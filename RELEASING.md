# Releasing Moonlight (rolling updates)

Moonlight updates itself from **GitHub Releases** of one repo. Set it up once, then every release is one command.

## One-time setup
1. Create a GitHub repo (private is fine), e.g. `yourname/moonlight`.
2. Put it in `update-source.json`:  `{ "repo": "yourname/moonlight" }`  (or set it in Moonlight Settings > Update).
3. Push this project to it.

## Cut a release
1. Bump `VERSION` (e.g. `2.6.1`).
2. Commit, then tag and push:
   ```
   git tag v2.6.1
   git push origin main --tags
   ```
3. `.github/workflows/release.yml` builds `Moonlight-Setup.zip` and publishes the Release.
4. Within a few hours every Moonlight install sees it and shows an "update available" toast
   (or Settings > Update > Check now). Updating keeps all settings, pins and your vault.

No build machine needed — GitHub builds it. `build-installer.ps1` also works locally if you'd rather upload by hand.
