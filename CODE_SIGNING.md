# Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org)

Signed releases start with the first release after SignPath Foundation accepts Po. Releases before that are not signed, and their release notes say so.

## What is signed

- Only `USB-Coder.exe`, the Po app, built from the source code in this repository by GitHub Actions on GitHub's own runners ([build-and-sign workflow](.github/workflows/build-and-sign.yml)).
- Every signing request is approved by hand before the app is signed.
- Nothing else is signed through SignPath. The engine and the AI models that Po downloads when you ask it to come from their official sources and keep their own publishers and licenses: the engine is the llama.cpp server from [Ollama's Windows release on GitHub](https://github.com/ollama/ollama/releases), signed by Ollama Inc., and the models come from [Hugging Face](https://huggingface.co).

## Team roles

- Committers and reviewers: [Cocokylez](https://github.com/cocokylez)
- Approvers: [Cocokylez](https://github.com/cocokylez)

## Privacy policy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

Po runs offline. It goes online only when you ask it to download its engine or models: in the window Po shows on a USB that has none yet, or with right-click > Coding model.... It then downloads them from GitHub (the engine, inside Ollama's Windows release) and Hugging Face (the models). The engine runs only on your PC: Po starts it in offline mode, reachable only from that PC and only with a key Po makes each time. It also goes online when you choose right-click > Check for updates...: it reads Po's newest release from GitHub and, if you agree, downloads it from there. The privacy policies of those sites apply to these downloads: [GitHub](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement), [Hugging Face](https://huggingface.co/privacy). Your chats, memory and settings stay in the `mind` folder on your USB.

## Removing Po

Po isn't installed into Windows: it runs from the USB. REMOVE PO in [README.txt](README.txt) lists what it can leave on a PC (its copy of a model, any engine download left there, the old engine's graphics files from Po 1.9 and older, and the plug-in helper if you turned it on) and how to delete it.
