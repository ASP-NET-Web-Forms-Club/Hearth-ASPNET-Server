---
name: hearth-web-server
description: Control and configure Hearth Portable Web Server (ASP.NET Web Forms, PHP, Python, Node.js, .NET Core) on Windows via CLI, manager_sites.json, and Windows Service state files.
---

# Hearth Portable Web Server Control Guide

Use this skill whenever you need to start, stop, configure, or inspect local websites hosted by **Hearth Portable Web Server**.

> Replace `<HEARTH_DIR>` with the folder containing `HearthPortableWebServer.Manager.exe` and `HearthPortableWebServer.Host.exe` (for example, `C:\tools\hearth-web-server`).

---

## 1. Multi-Site Manager CLI Commands (`Manager.exe` - Recommended)

`HearthPortableWebServer.Manager.exe` manages multiple sites across different runtimes (`PHP`, `ASP.NET`, `Python`, `Node.js`, `.NET Core`, `Other`) using `<HEARTH_DIR>\manager_sites.json` and communicates over Named Pipe IPC with `HearthManagerService` when running.

* **Show full CLI & AI integration help:**
  ```powershell
  & "<HEARTH_DIR>\HearthPortableWebServer.Manager.exe" --help
  ```
  *(Supported aliases: `-help`, `-h`, `/?`, `--guide`)*

* **List all configured sites & live status (table or JSON):**
  ```powershell
  & "<HEARTH_DIR>\HearthPortableWebServer.Manager.exe" --list
  & "<HEARTH_DIR>\HearthPortableWebServer.Manager.exe" --list --json
  ```

* **Add a new website (auto-picks next free port if `--port` is omitted):**
  ```powershell
  & "<HEARTH_DIR>\HearthPortableWebServer.Manager.exe" --add --name "my-site" --engine PHP --root "C:\www\my-site" --autostart true --autorestart true
  ```
  * Supported `--engine` values: `"PHP"`, `"ASP.NET"`, `"Python"`, `"Node.js"`, `".NET Core"`, `"Other"`.
  * Optional flags: `--port <n>`, `--script "<entry>"`, `--exe "<path>"`, `--start true|false`.

* **Edit an existing website (target by `--port`, `--name`, or `--id`):**
  ```powershell
  & "<HEARTH_DIR>\HearthPortableWebServer.Manager.exe" --edit --name "my-site" --new-port 8091 --root "C:\www\my-site-v2"
  & "<HEARTH_DIR>\HearthPortableWebServer.Manager.exe" --edit --port 8090 --new-name "renamed-site" --autostart true
  ```

* **Start / Stop a single website:**
  ```powershell
  & "<HEARTH_DIR>\HearthPortableWebServer.Manager.exe" --start --name "my-site"
  & "<HEARTH_DIR>\HearthPortableWebServer.Manager.exe" --stop --name "my-site"
  ```
  *(Can also target by `--port <port>`.)*

* **Delete a website entry (stops server; preserves files on disk):**
  ```powershell
  & "<HEARTH_DIR>\HearthPortableWebServer.Manager.exe" --delete --name "my-site"
  ```

* **Start / Stop all configured sites:**
  ```powershell
  & "<HEARTH_DIR>\HearthPortableWebServer.Manager.exe" --start-all
  & "<HEARTH_DIR>\HearthPortableWebServer.Manager.exe" --stop-all
  ```

* **Install / Uninstall background Windows Service (Admin required):**
  ```powershell
  & "<HEARTH_DIR>\HearthPortableWebServer.Manager.exe" --install-service
  & "<HEARTH_DIR>\HearthPortableWebServer.Manager.exe" --uninstall-service
  ```

---

## 2. Managing Sites Directly via `manager_sites.json`

You may also read or edit `<HEARTH_DIR>\manager_sites.json` (UTF-8 without BOM):

```json
[
  {
    "Id": "228c4c7fa2794b6a8aaefdcfd33771ca",
    "Name": "My ASP.NET Site",
    "Engine": "ASP.NET",
    "Port": 8080,
    "Root": "D:\\wwwroot\\myapp",
    "Script": "",
    "Executable": "",
    "AutoStart": true,
    "AutoRestart": false
  }
]
```

**Field Reference:**
* `Id`: 32-char hex GUID (`[guid]::NewGuid().ToString("N")`).
* `Name`: Display name of the site.
* `Engine`: One of `"ASP.NET"`, `"PHP"`, `"Python"`, `"Node.js"`, `".NET Core"`, or `"Other"`.
* `Port`: TCP port number (must be unique per site).
* `Root`: Absolute path, or path relative to `<HEARTH_DIR>` (e.g., `"wwwroot"`). Do not end with a trailing backslash.
* `Script`: Entry script or arguments (`ASP.NET`: `""`, `Python`: `"app.py"`, `Node.js`: `"server.js"`, `PHP`: optional router, `.NET Core`: `"run"` or DLL/EXE).
* `Executable`: Leave empty `""` to auto-discover bundled runtimes (`<HEARTH_DIR>\runtimes\...`), project `.venv`, or system `PATH`.
* `AutoStart`: If `true`, `HearthManagerService` automatically starts and keeps this site running.
* `AutoRestart`: If `true`, restarts non-ASP.NET sites automatically when source files change (live reload).

---

## 3. Controlling Sites When `HearthManagerService` Is Running

When the Windows Service `HearthManagerService` is active, its watchdog polls every ~1 second:
* **Check service status:** `Get-Service HearthManagerService`
* **Start/Stop the service (Admin):** `Start-Service HearthManagerService` / `Stop-Service HearthManagerService`
* **Temporary manual-stop file:** `<HEARTH_DIR>\manual_stopped.txt` lists ports (one per line) temporarily stopped without changing `AutoStart`.

---

## 4. Quick Single-Site ASP.NET Control (`Host.exe`)

Use `HearthPortableWebServer.Host.exe` directly to run or stop a standalone classic ASP.NET Web Forms site without modifying `manager_sites.json`:
* **Start:** `Start-Process -FilePath "<HEARTH_DIR>\HearthPortableWebServer.Host.exe" -ArgumentList '--port 8080 --root "D:\path\to\wwwroot"' -WindowStyle Hidden`
* **Stop:** `& "<HEARTH_DIR>\HearthPortableWebServer.Host.exe" --stop --port 8080`
