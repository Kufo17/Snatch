# Active browser capture

Load a page and press **Ctrl + Alt + Shift + D** or your custom shortcut. If the address bar still has focus, click inside the page first. Snatch avoids reading an address that you may still be editing. When it cannot read a link safely, it offers a manual HTTP or HTTPS field.

## What has been checked

The following browser checks used isolated profiles on Windows 11 x64 build 26300. They cover address capture. A site can still refuse a media request after the correct address is found.

| Browser | Evidence |
| --- | --- |
| Chrome 159.0.8154.59 | The compiled adapter returned the exact local HTTP address, including port, query and fragment. |
| Edge 159.0.4402.55 | The compiled adapter returned the exact local HTTP address, including port, query and fragment. |
| Firefox 153.0 | The clean profile stopped at the first-run terms dialog. Normal capture remains unverified. |
| Brave, Opera, Vivaldi and other compatible builds | The adapter code includes these targets. Live browser behavior remains unverified. |

Chrome and Edge exposed a native `OmniboxViewViews` edit control. A lookalike address field inside the test page did not change the captured URL. The automated suite covers clipboard restoration conditions. The clipboard fallback still needs a live browser test.

## How capture works

Snatch records the foreground window and process when the shortcut fires, before displaying a menu. Windows UI Automation searches for a native address field under the browser toolbar. Snatch rejects fields inside web documents, hidden and password controls, and focused address bars. It checks that the original window still owns focus before showing the menu.

The lookup has a 1.45-second deadline and permits at most two outstanding workers. Snatch does not poll the browser or clipboard while idle. If the browser omits the scheme, Snatch assumes HTTPS for public hosts and HTTP for loopback addresses.

When a recognized browser has no readable address control, Snatch can try **Ctrl + L**. It checks the focused control and browser again. If the value remains unavailable, Snatch may try **Ctrl + C**. It never types an address or presses Enter. It sends Escape to restore page focus only while the same browser and address field still have focus and no further input is detected. Unknown Chromium derivatives receive only a read-only accessibility check.

Clipboard fallback accepts an empty clipboard or ordinary Unicode text up to 1 MiB. It skips complex formats. Restoration requires browser ownership of the changed clipboard, a stable sequence number while locked and no detected intervening input. An interruption can leave the copied address on the clipboard. Windows clipboard history or third-party clipboard managers may retain a copy.

## Repeat the check

Follow the [desktop workflow](TESTING.md#desktop-workflow) for Chrome and Edge. For manual checks, start the [local fixture server](../tests/FixtureServer/README.md) and open [the test post](http://127.0.0.1:47329/post). Verify the four media choices, dismissal with Escape or an outside click, and capture with your chosen shortcut. Try a blank tab, a partially edited address and a non-browser window. Confirm that Snatch never navigates the browser or enters text in another application.

For implementation details, see Microsoft’s documentation on [UI Automation threading](https://learn.microsoft.com/en-us/dotnet/framework/ui-automation/ui-automation-threading-issues), [SendInput](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput), [clipboard sequence numbers](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getclipboardsequencenumber) and [clipboard ownership](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getclipboardowner).
