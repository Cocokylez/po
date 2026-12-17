# Signing Po with SignPath: one-time setup

SignPath Foundation signs open-source apps for free, and a signed Po isn't blocked by Windows Smart App Control. The flow: GitHub Actions builds `USB-Coder.exe` from this repository's code and runs all of Po's checks, SignPath signs it once you approve, and the signed app lands on a draft release for you to publish.

Until SignPath is set up, the workflow still builds and checks Po on every push to `main`, and a version tag still makes a draft release, just with an unsigned app.

The files:
- `.github/workflows/build-and-sign.yml`: the workflow (build, checks, signing, draft release).
- `.github/signpath/artifact-configuration.xml`: tells SignPath what to sign, and enforces the app's name (Po) and version.
- `CODE_SIGNING.md`: the code signing policy SignPath requires on the project's pages. README.txt and the release notes link to it.
- `.github/release-notes.md`: the text for each draft release.

## 1. Before you apply

- Turn on two-factor authentication on GitHub (Settings > Password and authentication). SignPath requires it for everyone on the team.
- Check the repository is public and shows README.txt, LICENSE and CODE_SIGNING.md, and that release v1.9 is there. SignPath only signs projects that are already released.

## 2. Apply

Apply at https://signpath.org/apply. Answers that fit Po:
- Project: Po, https://github.com/cocokylez/po, MIT license.
- What it is: an offline coding helper that runs from a USB stick on Windows.
- What gets signed: only `USB-Coder.exe`, built from source by GitHub Actions on GitHub-hosted runners.
- Downloads: only when the user asks, Po downloads its engine (the llama.cpp server inside Ollama's official Windows release on GitHub, signed by Ollama Inc.) and AI models (Hugging Face). This project doesn't sign those.

SignPath reviews the project before accepting it, which can take a while.

## 3. When SignPath accepts Po

SignPath gives you an organization ID, a project slug and the signing policy slugs (usually `test-signing` and `release-signing`), and an API token for submitting signing requests.

- If they ask for the artifact configuration, give them `artifact-configuration.xml`, or paste it into the project yourself.
- If they ask you to install the SignPath GitHub App on the repository, do that.
- On GitHub, open the repository's Settings > Secrets and variables > Actions:
  - Secrets tab: add `SIGNPATH_API_TOKEN` with the API token.
  - Variables tab: add `SIGNPATH_ORGANIZATION_ID` with the organization ID, and `SIGNPATH_PROJECT_SLUG` with the project slug if it isn't `po`.

## 4. Test run

1. Variables tab: add `SIGNPATH_SIGNING_POLICY_SLUG` with the value `test-signing`.
2. Actions > Build, check and sign Po > Run workflow.
3. If SignPath asks for approval, approve the request on the SignPath website.
4. The run's `USB-Coder-signed` artifact holds a test-signed app. Windows doesn't trust test signatures; this run only proves the setup works.
5. Delete the `SIGNPATH_SIGNING_POLICY_SLUG` variable, so real runs use `release-signing`.

## 5. Each signed release

1. In `Source\USB-Coder.cs`, raise both `AssemblyVersion` and `AssemblyFileVersion`, for example to `2.0.1.0`. Commit and push.
2. Tag the release and push the tag, for example `git tag v2.0.1`, then `git push origin v2.0.1`.
3. GitHub Actions builds and checks Po and sends it to SignPath. Approve the request on the SignPath website within an hour. If you miss it, re-run the workflow.
4. The signed app appears on a draft release named after the tag. Check it, then publish it. People with Po 1.9.1 or newer get it with right-click > Check for updates...

The workflow stops with an error if the tag doesn't match the app's version, if a check fails, or if the signed app's signature isn't valid.
