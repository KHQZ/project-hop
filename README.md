# Project Hop

Open any of your projects in **VS Code** or **Antigravity** with one click, without going through *New Window → Open Folder* every time.

Project Hop shows every folder inside your projects folder as a card. Click a card (or type a few letters and press Enter) and the project opens in a new editor window.

- Your most recent projects come first, with how long ago you worked on each one.
- If you use Claude Code, each card also shows how many Claude Code chats that project has.
- Pick the editor in the app: **VS Code** or **Antigravity**. The app remembers your choice.
- Keyboard: type to search, arrow keys to move, **Enter** to open, **Esc** to close.
- Arabic and English (follows your Windows language).
- Small (under 100 KB), works offline, no telemetry. It reads folder names and dates and starts your editor. That's all.

## Install

1. Download **ProjectHop.exe** from [Releases](../../releases/latest) and put it in a folder that will stay, for example `C:\Tools\ProjectHop\`.
2. Run it. Windows may show **"Windows protected your PC"** because the app is not signed. Click **More info → Run anyway**. (You can also build it yourself from the source code, see below.)
3. On the first run, choose the folder that holds your projects.
4. Pin it: press **Start**, type `Project Hop`, right-click it and choose **Pin to taskbar**. The app adds this Start menu shortcut on its first run.

Requires Windows 10 or 11 and VS Code and/or Antigravity installed in the default location.

## Settings

The folder icon at the bottom changes your projects folder. Everything is saved in `%APPDATA%\ProjectHop\settings.ini`:

```ini
folder=C:\my projects
editor=vscode        ; or antigravity
lang=en              ; optional: ar or en
```

## Build it yourself

Nothing to install: Windows already includes the C# compiler.

```powershell
git clone https://github.com/KHQZ/project-hop.git
cd project-hop
.\build.ps1                         # -> dist\ProjectHop.exe
.\build.ps1 -Image my-picture.png   # same, with your own picture as the icon
```

## Notes

Project Hop is an independent project. It is not affiliated with or endorsed by Microsoft, Google or Anthropic. VS Code, Antigravity and Claude are trademarks of their owners.

MIT License.

---

## بالعربي

**Project Hop** يفتح لك أي مشروع في **VS Code** أو **Antigravity** بضغطة وحدة، بدل ما تسوي كل مرة New Window ثم Open Folder وتدوّر على المجلد.

- كل مجلد داخل مجلد مشاريعك يطلع لك كرت، والأحدث يطلع أول.
- تختار المحرر من داخل البرنامج: VS Code أو Antigravity.
- تكتب أول حروف المشروع وتضغط Enter، و Esc يسكّره.

**التثبيت:** نزّل `ProjectHop.exe` من صفحة Releases وشغّله. إذا طلع لك تحذير ويندوز اضغط **More info** ثم **Run anyway**. أول مرة يسألك عن مجلد مشاريعك. بعدها اضغط Start واكتب `Project Hop`، وكليك يمين عليه ثم **Pin to taskbar**.
