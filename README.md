# lilclaude

A small see-through window that shows the Claude Code chat you have open in the Claude desktop app,
so you can keep an eye on it while you do something else.

![lilclaude with a screenshot popped out above it](docs/preview.png)

## Set it up

You need 64-bit Windows 10 or 11 and the [Claude desktop app](https://claude.ai/download).

**Let Claude do it.** Paste this into a Code chat (it needs git on your PC):

> Clone https://github.com/dickmichigan/lilclaude and run setup.cmd from it.

**Or do it yourself.** Click **Code > Download ZIP** above, extract it, and double-click `setup.cmd`.

That's all. lilclaude opens, finds your chats by itself, and follows whichever one you have open in Claude.
There is no account to connect and no key to paste. After that it's in your Start menu.

**Update:** get the new version and run `setup.cmd` again. Your settings are kept.
**Remove:** Settings > Apps > lilclaude, or run `uninstall.cmd`.

### About Windows warnings

`setup.cmd` builds the app from this source with the C# compiler that is already part of Windows.
There is no ready-made program to download, and it never asks for administrator rights.

- Windows may ask you to confirm before it runs a file from a downloaded ZIP. The app isn't signed with a paid
  certificate, so Windows can't name a publisher. Look through `setup.cmd` and `build.cmd` first if you like; they are short.
- If Smart App Control is on in Windows 11, it may block unsigned apps like this one altogether.

Made and tested on Windows 10. Windows 11 should work the same way but hasn't been tested yet.

## Using it

| To do this | Do this |
|---|---|
| Move it | Drag the top bar or any empty spot. It snaps to screen edges and corners, and squares off wherever it touches. |
| Resize it | Drag any edge or corner. Very small sizes hide the message box. |
| Change transparency | Gear icon, top right. Separate settings for window and text. At 0% it is invisible until the mouse is on it. |
| Keep it on top | Lock icon, top right. Orange means locked on top. |
| Let Claude cover it | Gear icon, then "Hide behind Claude". It stays on top of other apps but never covers Claude. |
| Keep it off the taskbar | Gear icon, then "Hide from taskbar". It then lives in the icons by the clock. |
| Get it back, or quit | Icon by the clock: left-click to show it, right-click for a menu. |
| Pick another chat | Click the chat name. "Follow the chat open in Claude" switches by itself. |
| Send a message | Type and press Enter. Shift+Enter adds a line. |
| Choose where media opens | Gear icon, then "Pop-out side". If there is no room there it uses the opposite side, then whichever other side has more room. |
| Open a screenshot or video | Click it. Click it again, or press Esc, to close. |

The window turns solid while the mouse is on it and fades when the mouse leaves. Typing changes nothing either way.
An open pop-out fades with it.

In the pop-out: scroll to zoom, drag to move around, double-click a picture to zoom in or fit.
`D` draws, `Ctrl+Z` undoes, `Ctrl+C` copies, `Ctrl+S` saves. While drawing, drag with the right button to move around.

## Good to know

- It shows Code sessions stored on this PC, not regular claude.ai chats.
- Replies appear a paragraph or step at a time, not word by word.
- Sending briefly brings Claude to the front, pastes your message, presses Enter, and returns you to
  where you were. It only presses Enter after confirming your text is in Claude's message box.
- Approvals and questions are answered in Claude itself. lilclaude tells you when one may be waiting.
- Chats are only read, never changed, and lilclaude itself sends nothing over the network.
- Settings are in `%LOCALAPPDATA%\Programs\lilclaude`. If something goes wrong, `error.log` is written there too.
  Read it before sharing it, since it can contain folder names from your PC.

## Changing it

The code is in `src`, in C#. `build.cmd` builds `lilclaude.exe` in this folder without installing it.

`build.cmd tests` builds the tests. They run on a pretend chat, which needs Python with Pillow
and any short video saved as `demo\media\clip.mp4`:

```
python tests\make_demo.py demo
tests\Tests.exe demo
tests\Tests.exe --robust demo2
tests\Tests.exe --bench demo3 0 quick
```

`tests\Tests.exe --mouse demo` moves your real mouse for a few seconds. `src\make_icon.py` redraws the icon.

---

Free to use, change and share under the [MIT license](LICENSE).

An unofficial tool, not made or endorsed by Anthropic. Claude is a trademark of Anthropic.
