<img src="docs/icon.png" width="96" alt="">

# Lidproof

**Close the lid. Keep working.**

Keep your laptop running with the lid closed. For downloads, long jobs, music or a coding agent that needs a few more hours.

One small icon, on **macOS** and **Windows**. Free, no account, nothing collected.

[**Download for Mac**](https://github.com/Drayk0/lidproof/releases/latest/download/Lidproof.dmg) · [**Download for Windows**](https://github.com/Drayk0/lidproof/releases/latest/download/Lidproof.exe) · [Français](README.fr.md)

![The Lidproof menu on macOS and on Windows](docs/screenshot.png)

## What it does

- Keeps the computer awake for 1, 4 or 12 hours, or until you turn it off
- Shows the time left in the Mac menu bar, or when you point at the Windows icon
- Turns itself off below 20% battery, and warns you below 30%
- On a Mac, also turns itself off if the machine gets too hot
- Puts your sleep settings back when it stops
- Speaks English and French, following your system

> [!WARNING]
> A closed laptop that keeps running gets warmer. Leave it in the open, never in a bag.

## Install on a Mac

macOS 14 or later, Apple Silicon or Intel.

1. [Download Lidproof.dmg](https://github.com/Drayk0/lidproof/releases/latest/download/Lidproof.dmg), open it and drag **Lidproof** onto the Applications folder.
2. Open it. macOS blocks it the first time, because the app is not notarized by Apple. Click **Done**.
3. Go to **System Settings › Privacy & Security**, scroll down and click **Open Anyway**.

Or do it all with one command in Terminal, without that warning:

```sh
curl -fsSL https://raw.githubusercontent.com/Drayk0/lidproof/main/install.sh | bash
```

The laptop icon appears in the menu bar. If you cannot see it, macOS has put it behind the **«** arrow: click the arrow, then drag the icon out while holding ⌘.

The first time you turn it on, Lidproof asks for an administrator password. [Here is why.](#how-it-works)

## Install on Windows

Windows 10 or 11.

1. [Download Lidproof.exe](https://github.com/Drayk0/lidproof/releases/latest/download/Lidproof.exe) and open it. If Windows shows a blue warning, click **More info**, then **Run anyway**: the app is not signed.
2. Click **Install**. The icon is at the bottom right, behind the **^** arrow if Windows hides it.

No administrator rights needed. Lidproof is then in the Start menu and in the installed apps of Windows.

## Updates

Once a day, Lidproof asks GitHub whether there is a new version. You choose what happens next in **Settings**, in its menu:

- **Notify me** (the default): a notification that opens the release page. Nothing is installed without you.
- **Install automatically**: the update is installed while Lidproof is off.
- **Never check**: Lidproof never uses the network.

An update is installed only if it carries the developer's signature.

## How it works

**macOS.** Only one system setting keeps a Mac awake with the lid closed: `pmset disablesleep`, which needs administrator rights. With your password, Lidproof adds a rule in `/etc/sudoers.d/lidproof` that allows two exact commands and nothing else: turning that setting on, and turning it off.

**Windows.** Lidproof asks Windows not to sleep for as long as it is on. On a laptop, it also sets the lid to "Do nothing", then restores your own choice.

If the app crashes, the computer can sleep again right away. If the power goes out, or if Windows has to restore the lid setting after a crash, that happens the next time Lidproof opens, which is why it opens with your session.

Windows does not share the temperature with ordinary apps, so there is no heat protection there. The lid part has been tested on virtual machines, not yet on a real laptop: if it does not work on yours, please [open an issue](https://github.com/Drayk0/lidproof/issues).

## Uninstall

In the Lidproof menu, choose **Settings › Uninstall Lidproof…** It puts your sleep settings back and removes everything it added. On Windows, you can also do it from the installed apps.

On a Mac, if Lidproof is already in the Trash, this removes what is left:

```sh
sudo rm /etc/sudoers.d/lidproof
defaults delete io.github.drayk0.lidproof
```

## Build it yourself

```sh
mac/build.sh        # needs Xcode 15.3 or later
```

```bat
windows\build.cmd   :: needs nothing, it uses the compiler that ships with Windows
```

The downloads are [built by GitHub](https://github.com/Drayk0/lidproof/actions) from the code you see here, and tested there on every change.

## License

[MIT](LICENSE)
