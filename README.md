# poe-notifier

Like [Dink](https://github.com/pajlads/DinkPlugin) for Path of Exile: posts level-ups and deaths to a Discord webhook, with a screenshot of the game window.

Path of Exile has no plugin system, so instead of hooking into the game this reads its `Client.txt` log file and never touches the game.
That limits what it can see: the log has level-ups, deaths, trades and a few other events, but nothing about loot drops or currency, so there is no Dink-style "valuable drop" alert.

![PoE Notifier window](docs/screenshot.png)

## Windows app (`PoeNotifier.exe`)

Download the latest `PoeNotifier-vX.Y.Z.exe` from [Releases](../../releases). Needs Windows 10/11 (.NET Framework 4.8, already installed).

- Big on/off toggle, also in the tray menu (right-click the tray icon; closing the window keeps it in the tray)
- Webhook URL + "Send test", log picker (PoE 1 / PoE 2 / browse)
- Post level-ups every N levels, optional deaths, optional screenshot
- "Windows HDR is on" fixes washed-out screenshots
- Settings live in `%APPDATA%\PoeNotifier\settings.ini` (the webhook URL is stored as plain text); crashes are logged to `crash.log` next to it

### If Windows blocks it

The exe is unsigned, and a program that screenshots a window and posts it over HTTP can look suspicious to heuristic scanners, so Windows may object. Only download it from this repo's Releases page. The release exe is built by CI from the source here, and you can also build it yourself (below).

- **"Windows protected your PC" (SmartScreen):** click *More info*, then *Run anyway*. Or right-click the exe, *Properties*, tick *Unblock*.
- **Defender deleted or quarantined it:** open *Windows Security*, *Virus & threat protection*, *Protection history*, pick the item, then *Actions*, *Allow on device*, and download it again. A new release is a new file, so you may need to repeat this after updating.
- Avoid excluding a whole folder like Downloads. If you want to exclude something, exclude only the folder the app lives in.

## Building

```
docker build -f app/Dockerfile --target export --output dist .
```

Builds and tests in a container and writes `dist/PoeNotifier.exe`. The build fails if a test fails.
Add `--build-arg VERSION=1.2.3` to stamp a version.

## Releases and versioning

Every push to `main` builds, tests and publishes a GitHub Release with `PoeNotifier-vX.Y.Z.exe` attached.
The version comes from the latest `v*` tag plus the commit messages since it (first release: `0.0.1`):

| Commit message | Bump |
|---|---|
| `type!: ...` or `BREAKING CHANGE` in the body | major |
| `feat: ...` / `feat(scope): ...` | minor |
| anything else | patch |

Pull requests build and test but don't release.

## Node version (legacy)

`index.js` is the original WSL/Node version (`.env` with `WEBHOOK_URL`, then `npm start`; `npm test` for the parser tests).
It does the same thing for level-ups only.
