# Fast Actions privacy policy

Last updated: 28 December 2026

Fast Actions does not collect, store on a server, sell or share any personal information. It has no account, analytics, advertising or telemetry, and the app itself makes no network connections.

## What the app accesses on your PC

- **Keyboard input.** To notice its global shortcut (Win+Shift+Space by default), Fast Actions uses a Windows keyboard hook. While running, it checks each key press against that shortcut. While you record a new shortcut, it reads the keys you press until you finish or cancel. Key presses are not logged; only the shortcut you choose is saved.
- **Your tiles and settings.** These are saved in `config.yaml` in the app's local data folder, together with any custom icons you put there.
- **Error logs.** If something goes wrong, details are written to log files in the same folder. They can include file paths and the keys of tiles you edited. They never leave your PC unless you send them to someone.

## What happens when you use a tile

A tile opens the program, folder, website or Windows setting you configured, or sends the shortcut you configured. Those programs and websites have their own privacy policies.

## Deleting your data

Use **Open config folder** in the tray menu and delete the files. Uninstalling the Microsoft Store version removes them for you.

## Questions

Open an issue at <https://github.com/Luttik/fast-action/issues>. Changes to this policy are visible in the history of this file.
