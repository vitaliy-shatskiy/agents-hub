# Set up Agents Hub with Claude Code

Hand this file to your own Claude Code and say "set up Agents Hub for me". It is written for that agent: check, prepare, let the human install, connect the hooks, verify. The steps for a human are in the [README](../README.md#install).

## Rules for the agent

- The steps marked **Human** need an administrator terminal or a passkey. Show the command, say what it does, and wait until the user says it is done. Do not start an elevated terminal yourself, and do not look for a way around it.
- Never bypass a confirmation: no Windows prompt, no permission prompt of Claude Code.
- The link that `aghub site enroll` prints is a secret. Do not ask the user to paste it, and never print or open it.
- Never overwrite `settings.json`. Copy it first, add to it, and show the user the change before you write it.
- Never edit the service's registry values or anything in `C:\ProgramData\AgentsHub`.
- When a check fails, stop and say what is missing. Install a missing tool only after the user agreed.
- A variable may not survive from one of your commands to the next. Each block below sets what it uses.

## 1. Check the requirements

These commands only read:

```powershell
$env:PROCESSOR_ARCHITECTURE                # AMD64
dotnet --list-runtimes                     # Microsoft.NETCore.App 11.x and Microsoft.AspNetCore.App 11.x
Get-Service AgentsHub -ErrorAction SilentlyContinue
Get-NetTCPConnection -LocalPort 18960 -State Listen -ErrorAction SilentlyContinue
```

- `dotnet` is not found, or one of the two 11.x lines is missing: a runtime is missing. The user installs both in an administrator terminal (**Human**):

  ```powershell
  winget install Microsoft.DotNet.Runtime.11 Microsoft.DotNet.AspNetCore.11
  ```

- The service `AgentsHub` exists: the hub is already installed. Skip to step 4, or follow [Upgrade](operations.md#upgrade).
- Port 18960 is taken and there is no service `AgentsHub`: tell the user which program holds it. The hub would run without its web site.

## 2. Get the program

Ask the user where to put the download. This gets the zip and its hash file from the latest release:

```powershell
$dir = "$HOME\Downloads"                   # the directory the user named
$release = Invoke-RestMethod https://api.github.com/repos/vitaliy-shatskiy/agents-hub/releases/latest
$release.assets | ForEach-Object { Invoke-WebRequest $_.browser_download_url -OutFile "$dir\$($_.name)" }
$zip = "$dir\$($release.assets.name -like '*-win-x64.zip')"
(Get-FileHash $zip).Hash -eq (-split (Get-Content "$zip.sha256"))[0]     # True
$zip
```

`False`: stop, delete both files and tell the user. Only after `True`, extract the file whose name the last line printed:

```powershell
$zip = '<the full name of the zip>'
Expand-Archive $zip ($zip -replace '\.zip$')
```

Tell the user that the program is not signed: where Smart App Control is on, Windows blocks it. Turning that off is the user's decision, not yours.

To build from source instead, follow [Build from source](../README.md#build-from-source). Its two install commands take the place of those in step 3.

## 3. Install (Human)

Ask the user to open a terminal with **Run as administrator**, as the Windows user you run as, and to go to the extracted folder. Give the steps one at a time.

1. The dry run. It changes nothing:

   ```powershell
   .\cli\aghub.exe install
   ```

   Offer to explain the plan. A line that starts with `blocked:` names a problem to solve first. `You must install .NET to run this application`, or `install or update .NET`, means that a runtime of step 1 is missing.

2. The installation, only when the user agrees with the plan:

   ```powershell
   .\cli\aghub.exe install --apply
   ```

   It also puts `aghub` on the machine `Path`.

Check it yourself. Your own terminal still has the old `Path`, so use the full name:

```powershell
(Get-Service AgentsHub).Status             # Running
& "$env:ProgramData\AgentsHub\bin\current\cli\aghub.exe" --version
```

## 4. Register the project

Ask for the directory of the first project, its name and a short key in capitals, for example `DEMO`:

```powershell
& "$env:ProgramData\AgentsHub\bin\current\cli\aghub.exe" project add --key DEMO --name "Demo shop" --path C:\src\demo-shop
```

## 5. Connect the hooks

The `hooks` block is in [`deploy/hooks.settings.json`](../deploy/hooks.settings.json). It is not in the zip. Read it from the tag of the installed version, here 0.1.0; in a checkout, read the file.

```powershell
Invoke-RestMethod https://raw.githubusercontent.com/vitaliy-shatskiy/agents-hub/v0.1.0/deploy/hooks.settings.json | ConvertTo-Json -Depth 10
```

1. Find the user's settings file and read it. `CLAUDE_CONFIG_DIR` moves it. When there is none, start from `{}`:

   ```powershell
   if ($env:CLAUDE_CONFIG_DIR) { "$env:CLAUDE_CONFIG_DIR\settings.json" } else { "$HOME\.claude\settings.json" }
   ```

2. Copy it to `settings.json.bak-<date>` beside it.
3. For each event of the block, append its entry to the array of the same event. Keep every hook that is already there, and skip an entry that calls the same `aghub-hook` command.
4. Show the user the change and ask. Write the file only after a yes.
5. Read back the file you wrote and check that it is valid JSON. No output means that it is:

   ```powershell
   $settings = if ($env:CLAUDE_CONFIG_DIR) { "$env:CLAUDE_CONFIG_DIR\settings.json" } else { "$HOME\.claude\settings.json" }
   Get-Content $settings -Raw | ConvertFrom-Json | Out-Null
   ```

## 6. Open the web site (Human)

In a new administrator terminal:

```powershell
aghub site enroll
```

The user opens the printed link in the browser and registers a passkey. The link works once, for 10 minutes. Afterwards the site is at `http://localhost:18960/`.

## 7. Verify

Ask the user to restart Claude Code in the project's directory, from a new terminal: only a new session has the new `Path` and the hooks. That session can check:

```powershell
aghub add "Try Agents Hub" --p P3 --size XS
aghub ready
```

Pass = the session began with a short summary from the hub, and `aghub ready` lists the new task. The task also shows on the site.

Then tell the user what is still off: memory, graph, search and scheduled jobs. [Configuration](../README.md#configuration) says how to switch them on. They may delete the zip and the extracted folder.

## Undo

- Hooks: remove the entries that call `aghub-hook` from `settings.json`, or copy the backup back.
- The hub (Human, administrator terminal): `aghub install uninstall` is a dry run, and `--apply` removes the service and the `Path` entry. [Uninstall](operations.md#uninstall) says what stays.
