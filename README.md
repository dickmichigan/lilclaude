# lilclaude

A small see-through window for your Claude Code chat, so you can keep an eye on Claude while you do something else.

![A video fills the screen. lilclaude sits in the bottom right corner showing a chat, and a screenshot from that chat is open beside it with one bar circled in red.](docs/hero.png)

| Mouse away: see-through | Mouse on it: solid | Settings: the gear icon |
|---|---|---|
| <img src="docs/mouse-away.png" width="250" alt="The chat window with the video showing through it. The text is still readable."> | <img src="docs/mouse-on.png" width="250" alt="The same window, now solid, with its four buttons showing at the top right."> | <img src="docs/settings.png" width="250" alt="The settings panel, with sliders for transparency and text size, a choice of pop-out side, and two switches."> |

## Set it up

You need Windows 10 or 11 (64-bit) and the [Claude desktop app](https://claude.ai/download).

1. Download **Source code (zip)** from the [latest release](https://github.com/dickmichigan/lilclaude/releases/latest).
2. Right-click the ZIP and choose **Extract All**.
3. Open the extracted folder and double-click **`setup.cmd`**.

That's it. lilclaude opens and shows the chat you have open in Claude. There is nothing to connect or sign in to, and it's in your Start menu from then on.

**Or let Claude do it.** If you have git, paste this into a Code chat:

> Clone https://github.com/dickmichigan/lilclaude and run setup.cmd from it.

- **Update:** download the new version and run `setup.cmd` again. Your settings are kept.
- **Remove:** go to Settings > Apps > lilclaude.

<details>
<summary><b>Will Windows show a warning?</b></summary>

It might ask you to confirm before running a file from a downloaded ZIP. The app isn't signed with a paid certificate, so Windows can't name a publisher. If Smart App Control is on in Windows 11, it may block the app altogether.

Setup never asks for administrator rights and downloads nothing. It builds the app from this source with the compiler that is already part of Windows. `setup.cmd` and `build.cmd` are short, so you can read them first.

Tested on Windows 10. Windows 11 should work the same way but hasn't been tested yet.
</details>

## Using it

| To | Do this |
|---|---|
| Move or resize it | Drag the top bar, or any edge. It snaps to the sides of your screen. |
| Reply to Claude | Type and press `Enter`. `Shift+Enter` adds a line. |
| Switch chats | Click the chat name. |
| Open a screenshot or video | Click it. `Esc` closes it. |
| Zoom or draw on it | Scroll to zoom, press `D` to draw, `Ctrl+Z` to undo. |
| Copy or save it | Press `Ctrl+C` or `Ctrl+S`. |
| Keep it above other windows | Click the lock. Orange means on. |
| Let Claude cover it | Gear icon, **Hide behind Claude**. |
| Keep it off the taskbar | Gear icon, **Hide from taskbar**. It stays by the clock. |
| Make it easier to read | Gear icon. Raise **Text size**, or set both transparency sliders to 100% to stop the fading. |

## If something isn't right

- **You can't find the window.** Click its icon by the clock (it may be behind the small arrow there). At 0% it's invisible until your mouse is on it.
- **Your chat isn't there.** It shows Code chats stored on this PC, not regular claude.ai chats.
- **Your message didn't send.** The reason shows just above the message box, and your text stays there. If Claude is asking you a question, answer it in Claude first.
- **Something else.** [Open an issue](https://github.com/dickmichigan/lilclaude/issues). If there is an `error.log` in `%LOCALAPPDATA%\Programs\lilclaude`, it helps, but read it first because it can include folder names from your PC.

## Your privacy

lilclaude only reads your chats and never changes them. It sends nothing over the network itself. When you reply, it pastes your message into the Claude app and presses Enter there, so Claude comes to the front for a moment.

<details>
<summary><b>For developers</b></summary>

The code is C#, in `src`. `build.cmd` builds `lilclaude.exe` in this folder without installing it, and `build.cmd tests` builds the tests. They run on a pretend chat, which needs Python with Pillow and any short video saved as `demo\media\clip.mp4`:

```
python tests\make_demo.py demo
tests\Tests.exe demo
tests\Tests.exe --robust demo2
tests\Tests.exe --bench demo3 0 quick
```

`tests\Tests.exe --mouse demo` moves your real mouse for a few seconds. `src\make_icon.py` redraws the icon.
</details>

---

Free to use, change and share under the [MIT license](LICENSE). An unofficial tool, not made or endorsed by Anthropic. Claude is a trademark of Anthropic.
