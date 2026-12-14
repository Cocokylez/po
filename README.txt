Po (USB-Coder) - an offline coding helper that lives on a USB stick

INSTALL ON YOUR OWN USB
  1. Download USB-Coder.exe from https://github.com/cocokylez/po/releases
  2. Double-click it. If Windows says it protected your PC, click
     More info, then Run anyway (Po isn't signed by a company).
  3. Plug in a USB, pick it in the list and click Install. Po goes into a
     USB-Coder folder on that USB and opens from there.
  4. Po asks which models to download (internet needed once, about 8 GB).
     The ticked ones suit most PCs; add the big model for strong PCs.
  Needs Windows 10 or 11 (64-bit) and a USB of 16 GB or more (64 GB with
  the big model), formatted as exFAT or NTFS. FAT32 fits only the small
  model. You can delete the downloaded USB-Coder.exe afterwards.

UPDATE
  Quit Po, download the new USB-Coder.exe, run it and pick the same USB.
  The app is replaced; models, memory and settings stay.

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
  Po never browses the web. It goes online only when you ask it to
  download its engine or models (right-click > Coding model...).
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
  bin\llamafile.exe   the engine that runs the models. Keep it.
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
  On a PC with an NVIDIA or AMD graphics card, Po uses the card by itself.
  Built-in Intel graphics are used only if they pass the engine's check;
  otherwise Po runs on the processor.
  On its first start on a PC, Po copies the model it uses to that PC, so
  later starts take seconds instead of minutes. The big model's first start
  on a PC can take several minutes.

MOVING TO A NEW USB
  Use a USB of 64 GB or more, formatted as exFAT or NTFS (not FAT32: it
  can't hold files over 4 GB). Quit Po, copy the whole USB-Coder folder to
  the new USB, then open Po once from the new USB. The plug-in helper
  follows it from then on.

BUILD FROM SOURCE
  powershell -ExecutionPolicy Bypass -File Source\Build.ps1
  builds USB-Coder.exe next to the Source folder, using the C# compiler
  that comes with Windows. Source\Run-*.ps1 run the checks.

LICENSE
  Po is free to use, copy, change and share under the MIT license (see
  the LICENSE file). The engine and models Po downloads keep their own
  licenses, listed on their GitHub and Hugging Face pages.
