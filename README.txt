Po (USB-Coder) - an offline coding helper that lives on a USB stick

INSTALL ON YOUR OWN USB
  1. Download USB-Coder.exe from https://github.com/cocokylez/po/releases
  2. Double-click it. If Windows says it protected your PC, click
     More info, then Run anyway. If Smart App Control blocks it, there is
     no Run anyway: see SMART APP CONTROL below.
  3. Plug in a USB, pick it in the list and click Install. Po goes into a
     USB-Coder folder on that USB and opens from there.
  4. Po asks which models to download (internet needed once, about 10 GB).
     The ticked ones suit most PCs; add the big model for strong PCs.
  Needs Windows 10 or 11 (64-bit) and a USB of 16 GB or more (64 GB with
  the big model), formatted as exFAT or NTFS. FAT32 fits only the small
  model. You can delete the downloaded USB-Coder.exe afterwards.

UPDATE
  Right-click Po > Check for updates... Po asks GitHub for its newest
  version and, if you say yes, downloads and checks it, closes, and opens
  again updated. Chats, memory, models and settings stay; the old app is
  kept in mind\backups\USB-Coder-before-update.exe.
  Po 1.9 and older don't have this yet: quit Po, download the new
  USB-Coder.exe, run it and pick the same USB.
  Po 2.0 runs on a new engine. After updating from Po 1.9.x, Po asks to
  download it once (1.8 GB) and removes the old one; your models stay.

SMART APP CONTROL
  On Windows 11 PCs with Smart App Control on, Windows can block apps
  that aren't signed, with no Run anyway button. Since Po 2.0, Po's engine
  is signed (by Ollama Inc.), so Windows lets it run. The app itself,
  USB-Coder.exe, isn't signed yet, so on those PCs either:
  - wait for a signed release (see CODE SIGNING POLICY), or
  - turn Smart App Control off in Windows Security > App & browser
    control > Smart App Control settings. This lowers the PC's protection.

START
  Double-click USB-Coder.exe. A small white box appears.
  Type your question and press Enter. When Po finishes, the answer is
  already on your clipboard: paste it anywhere with Ctrl+V.
  If you turned on "Open Po when USB is plugged in", Po opens by itself
  when you plug this USB into that PC.
  Before unplugging, quit Po (right-click > Quit) or use Windows' Eject,
  so nothing is cut off while Po is saving.

KEYS
  Enter         send
  Shift+Enter   new line
  Esc           stop Po while it works, otherwise hide the box
  Ctrl+Alt      show or hide Po

MOUSE
  Drag the dots on the left edge to move the box.
  Drag the left or right edge to make it wider or narrower.
  Scroll over Po's answer under the box to read all of it.
  Right-click the box for the menu: paste, stop, attach a file, new chat,
  copy reply, save a good answer, memory, coding model, plug-in opening, quit.

CHAT COMMANDS
  /new               start a new chat
  /memory            see what Po remembers and has learned
  /remember <text>   save a note about you or your work
  /forget <words>    delete memories and learned answers that match

LEARNING
  Po never browses the web. It goes online only when you ask it to:
  to download its engine or models (right-click > Coding model...) or to
  check for updates (right-click > Check for updates...).
  Po learns from how you react to its answers. "thanks", "it works" or
  "salamat" mean good; "error", "wrong" or "doesn't compile" mean bad.
  Good code answers are saved in mind\examples.json and used as a guide
  for similar questions later.

FOLDERS
  USB-Coder.exe       the app
  usb-coder.id        tells the plug-in helper this is your Po USB. Keep it.
  models\coder.gguf   the 7B coding model (Qwen2.5-Coder 7B), for ordinary PCs. Keep it.
  models\small.gguf   the small model (Qwen3.5 4B), for PCs with little memory.
  models\big.gguf     the big model (Qwen3.6 35B-A3B), for strong PCs, when present.
  bin\engine\         the engine that runs the models (llama.cpp from Ollama,
                      signed by Ollama Inc.). Keep it.
  mind\               Po's memory: settings, chats, learned answers, logs, backups
  Source\             the code. Build.ps1 rebuilds the app; Run-*.ps1 run the checks.

MODELS AND SPEED
  Each time Po starts, it checks the PC's memory and graphics card and
  picks a model by itself:
  - big.gguf on PCs with about 32 GB of memory, or 16 GB plus a graphics
    card with 16 GB of its own memory;
  - coder.gguf on PCs with about 16 GB of memory, like a normal laptop;
  - small.gguf on PCs with less.
  If the big model fails to start on a PC, Po remembers that PC and uses a
  lighter model there from then on.
  On a PC with an NVIDIA, AMD or Intel Arc graphics card, Po uses the
  card by itself. Built-in graphics aren't used: they share the PC's
  memory and ran slower than the processor in Po's tests.
  On its first start on a PC, Po copies the model it uses to that PC, so
  later starts take seconds instead of minutes. The big model's first start
  on a PC can take several minutes.

MOVING TO A NEW USB
  Use a USB of 64 GB or more, formatted as exFAT or NTFS (not FAT32: it
  can't hold files over 4 GB). Quit Po, copy the whole USB-Coder folder to
  the new USB, then open Po once from the new USB. The plug-in helper
  follows it from then on.

REMOVE PO
  Po doesn't install into Windows: it runs from the USB. To remove it:
  1. Quit Po (right-click > Quit Po).
  2. If Po opens on plug-in, right-click Po > Stop opening Po on plug-in,
     then delete %LOCALAPPDATA%\USB-Coder-Helper on that PC.
  3. On each PC where Po ran, delete %LOCALAPPDATA%\Po (Po's copy of the
     model it uses, up to 21 GB, and any engine download left there).
     If Po 1.9 or older ran there, also delete %USERPROFILE%\.llamafile
     (that old engine's graphics files).
  4. Delete the USB-Coder folder from the USB. This deletes your chats
     and memory too.

BUILD FROM SOURCE
  powershell -ExecutionPolicy Bypass -File Source\Build.ps1
  builds USB-Coder.exe next to the Source folder, using the C# compiler
  that comes with Windows. Source\Run-*.ps1 run the checks. On a PC with
  Smart App Control on, Windows may block a build you make yourself,
  because it isn't signed.

LICENSE
  Po is free to use, copy, change and share under the MIT license (see
  the LICENSE file). The engine and models Po downloads keep their own
  licenses, listed on their GitHub and Hugging Face pages.

CODE SIGNING POLICY
  Free code signing provided by SignPath.io (https://about.signpath.io),
  certificate by SignPath Foundation (https://signpath.org).
  Signing starts with the first release after SignPath Foundation accepts
  Po; releases before that aren't signed. Only USB-Coder.exe is signed
  through SignPath, and only when GitHub Actions built it from this code.
  The engine Po downloads is signed by its publisher, Ollama Inc. Team
  roles and privacy policy: CODE_SIGNING.md
