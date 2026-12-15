# poe-notifier

Like [Dink](https://github.com/pajlads/DinkPlugin) for Path of Exile: posts level-ups and deaths to a Discord webhook, with a screenshot of the game window.

Path of Exile has no plugin system, so instead of hooking into the game this reads its `Client.txt` log file. It doesn't inject into or modify the game; the only other thing it does is take a screenshot of the game window.
That limits what it can see: the log has level-ups, deaths, trades and a few other events, but nothing about loot drops or currency, so there is no Dink-style "valuable drop" alert.
A drop alert would have to read the screen instead (recognising item names in screenshots). That is not built, and may or may not happen later.

![PoE Notifier window](docs/screenshot.png)

## Windows app (`PoeNotifier.exe`)

Download the latest `PoeNotifier-vX.Y.Z.exe` from [Releases](../../releases). Needs Windows 10 (version 1903 or later) or Windows 11, and .NET Framework 4.8, which comes with those versions of Windows.

- Big on/off toggle, also in the tray menu (right-click the tray icon; closing the window keeps it in the tray)
- Webhook URL + "Send test", log picker (PoE 1 / PoE 2 / browse)
- Only posts for your own characters: they are found automatically in the log (a character is recognised when it reaches level 2, which the game only ever announces for your own characters), and you can click any name to switch it off
- Post level-ups every N levels (one-click chips for 1, 2 and 5, or type your own number), and optionally deaths
- Screenshots are full resolution, taken even while the game is behind other windows, and HDR-aware: Windows HDR is detected automatically and converted to normal colours, with no setting to change
- Screenshots only happen when you act, in one of two ways that you can use separately or together. **On demand:** press a hotkey in the game (default **Ctrl+Shift+F9**, click the box to change it) to post a screenshot, captioned with your latest level-up or death if it was in the last 5 minutes. **Ask before each post:** a small prompt appears at the bottom of the screen (it doesn't take focus from the game), and the post waits for your answer: **With screenshot**, **Text only**, or **Skip**. No answer within 30 seconds counts as Skip
- Settings live in `%APPDATA%\PoeNotifier\settings.ini` (the webhook URL is stored as plain text); crashes are logged to `crash.log` next to it

### Debug mode

To try the posts without having to level up or die, start the app with `--debug` (for example `PoeNotifier.exe --debug` from a command prompt, or add it to the end of a shortcut's Target). Two extra buttons appear next to the hotkey box:

- **Fake level-up** posts a made-up level-up for your first ticked character, at 10 times your "level-ups every" setting.
- **Fake death** posts a made-up death (only if **Deaths** is ticked).

They go through the same steps as real events, including the "ask before each post" prompt, and really post to your webhook, marked `[debug]`. They don't change your character list.

### Grinding Gear Games' rules

This product isn't affiliated with or endorsed by Grinding Gear Games in any way.

GGG's [developer docs](https://www.pathofexile.com/developer/docs) allow executable apps that run independently from the game ("while not encouraged, these are permitted"), and say apps that use information from the screen, the clipboard or the game's logs must follow their overlay rules: the user must be aware of what the app does with the data, and "reading from the screen or clipboard may only be performed once per manual key press". They add that breaking their guidelines "can result in account termination".

This app reads `Client.txt` and the window image only; it sends no input to the game, reads no game memory and injects nothing. Because of the rule above, it never takes a screenshot on its own: each one happens after you press the hotkey or click Yes on the prompt. GGG hasn't said how it treats tools like this, so use it at your own risk.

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
