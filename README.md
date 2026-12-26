# Pingt

ping the way admins want it: every reply with a timestamp, outages with start and duration, several targets at
once – right in the familiar Windows console.

**Website and download:** https://www.speed-soft.de/go/pingt

## Features

- **Timestamp on every reply** with date, time and milliseconds, so you see exactly when a connection dropped.
- **Runs continuously** until you press Ctrl+C, like `ping -t`.
- **Outage analysis:** The statistics list every period with replies and every outage separately, with start,
  end, duration and count.
- **Response time statistics:** minimum, maximum, average, median, 95th percentile and jitter, so you see whether
  a connection is slow, unsteady or only has single outliers.
- **Several targets at once:** `server01..03`, `192.168.1.10..14`, `web01+3` or a list like `router 8.8.8.8`
  show all targets in one live table with status, response times, losses and outages (up to 256).
- **Status in the title bar:** sent, received and lost packets with loss rate and running time, visible in the
  taskbar too.
- **Log file:** `-o` writes everything to a file in addition to the console output. With several targets, one file
  contains the status changes and the statistics of all targets.
- **Compact output:** `-q` shows only the start and end of each outage, for runs over days.
- **Slow replies:** `-m 100` marks every reply above 100 ms with `(slow)` and in cyan, and counts them in the statistics.
- **Colored output:** green, cyan for slow replies, yellow on losses, red on total failure.
- **Familiar options:** `-a -f -i -l -n -w -4 -6` work as in the Windows `ping`.
- **Single file:** a native executable, no .NET installation required.
- **English and German**, following the Windows display language.

## Installation

Windows 10 and 11 (64-bit). After the installation, `pingt` is available in every new console window.

| Method | Install | Update |
|---|---|---|
| WinGet | `winget install Speed-Soft.Pingt` | `winget upgrade Speed-Soft.Pingt` |
| Chocolatey | `choco install pingt` | `choco upgrade pingt` |

Portable: Download `pingt.exe` from https://www.speed-soft.de/go/pingt or directly in the console:

```
curl -L -o pingt.exe https://www.speed-soft.de/go/pingt-download
```

The SHA-256 checksum of every version is listed on the website.

### Development builds

Development builds from `main` are published on demand. These builds are unsigned and untested; SmartScreen
or Smart App Control may warn about them or block them.

```
irm "https://www.speed-soft.de/go/pingt-install?channel=dev" | iex
```

The script installs `pingt.exe` to `%LOCALAPPDATA%\Programs\Pingt` and adds the folder to the user PATH.
Portable: https://www.speed-soft.de/go/pingt-download?channel=dev

To uninstall:

```
irm https://www.speed-soft.de/go/pingt-uninstall | iex
```

## Usage

```
pingt [options] target_name[..range|+count] [target_name ...]
```

| Option | Description |
|---|---|
| `-a` | Resolve addresses to hostnames. |
| `-f` | Set Don't Fragment flag in packet (IPv4 only). |
| `-i TTL` | Time To Live (default 128). |
| `-l size` | Send buffer size (default 32, max. 65500). |
| `-m threshold` | Mark replies that take longer than this time in milliseconds as slow. |
| `-n count` | Number of echo requests to send (default: until Ctrl+C). |
| `-o <output_file>` | Write the output to a file. Caution: An existing file is overwritten without prompting. |
| `-q` | Compact output: Shows only when the target fails or replies again. |
| `-w timeout` | Timeout in milliseconds to wait for each reply (default 4000). |
| `-4` | Force using IPv4. |
| `-6` | Force using IPv6. |
| `-v` | Print version and exit. |
| `-h`, `--help`, `/?` | Print help and exit. |

Target name modifiers (optional, choose one, max. 256 hosts):

| Modifier | Example | Pings |
|---|---|---|
| `..range` | `host01..03` | host01, host02, host03 |
| | `192.168.1.1..3` | 192.168.1.1, 192.168.1.2, 192.168.1.3 |
| | `FE80::FFFD..FF` | FE80::FFFD, FE80::FFFE, FE80::FFFF |
| `+count` | `host01+2` | host01, host02, host03 |
| | `192.168.1.1+2` | 192.168.1.1, 192.168.1.2, 192.168.1.3 |
| | `FE80::FFFD+2` | FE80::FFFD, FE80::FFFE, FE80::FFFF |

Several targets are separated by spaces or commas, each with its own modifier, up to 256 hosts in total. A target
given twice is pinged once.

| Targets | Pings |
|---|---|
| `router 8.8.8.8 server01..02` | router, 8.8.8.8, server01, server02 |
| `router,web01+1` | router, web01, web02 |

| Key | Action |
|---|---|
| Ctrl+Break (Linux: Ctrl+\\) | Show statistics and continue. With several targets, only the outages. |
| Ctrl+C | Stop pinging. |
| H | With several targets, hide or show the unreachable ones. |
| Arrow keys, Page Up, Page Down, Home, End | Scroll the table of several targets if not all of them fit into the window. |

### Several targets

With more than one target, Pingt shows a table that is updated continuously:

```
Running for 00:12:41 - 2 OK, 1 down, 1 unreachable                                                           H: Hide

Target                   Status          Time   Min.   Max.      Avg.    95%    Jitter                 Lost  Outages
--------------------------------------------------------------------------------------------------------------------
router [192.168.1.1]     OK               1ms    1ms    4ms    1.02ms    1ms    0.04ms           0/761 (0%)        0
server01 [192.168.1.21]  OK               2ms    1ms    9ms    2.11ms    3ms    0.28ms        3/761 (0.39%)        2
server02 [192.168.1.22]  Down 00:00:14      -    2ms   11ms    2.38ms    4ms    0.61ms       14/761 (1.84%)        1
192.168.1.50             Unreachable        -    n/a    n/a       n/a    n/a       n/a    761/761 (100.00%)        1
--------------------------------------------------------------------------------------------------------------------
```

- With many targets, the pings are spread over each second instead of being sent all at once.
- The title bar shows how many targets are OK, down and unreachable, here `2/1/1`.
- The Lost column shows lost and sent requests, for example 3 of 761.
- Ctrl+Break lists all outages so far and continues, with the targets in the same order as in the table. The end of a
  run shows the table with all targets and the list of outages.
- H hides all targets that never replied and counts them in one line, useful for ranges with unused addresses. They are
  still pinged and appear with their first reply. A target that is down stays visible. The list of outages and the table
  at the end leave out the hidden targets, too. Press H again to show them.
- `-o` writes every status change to the file at once, plus everything Pingt shows at the end.
- Median, 95% and Jitter have the same meaning as in the [statistics](#statistics). They appear as soon as the window
  is wide enough, the median last.
- If the window is too low for all targets, those that are down come first, then those that reply and the unreachable
  ones last. The arrow keys, Page Up, Page Down, Home and End scroll through them.
- In a narrow window, the addresses and less important columns are hidden.
- `-m` adds the Slow column and shows slow targets with the status Slow in cyan. `-q` has no effect.
- If the output is redirected to a file, Pingt writes the status changes line by line instead of the table.

### Statistics

Ctrl+Break and the end of a run show the statistics. Lost requests count only in the Lost column; all times are
calculated from the replies.

| Column | Meaning |
|---|---|
| Slow | Replies above the threshold of `-m` and their share of all replies. Only shown with `-m`. |
| Min., Max. | Fastest and slowest reply. |
| Avg. | Sum of all reply times divided by their number. Single outliers raise it noticeably. |
| Median | Middle value of the sorted reply times: half of the replies were faster. Outliers hardly change it. |
| 95% | 95% of the replies took at most this long. Value at rank 95% of the sorted reply times, rounded up (nearest rank). Meaningful from about 100 replies. |
| Jitter | Average difference between consecutive replies: how much the reply time fluctuates. Matters for voice and video calls. Pingt averages over the whole run; phones and Wireshark show the smoothed one-way jitter of RFC 3550, so their values differ. |

If the average is far above the median, single outliers distort it. If the 95% value is far above the median,
the connection stalls regularly, typical for weak Wi-Fi or a saturated upload.

## Examples

| Command | Result |
|---|---|
| `pingt server01` | Runs continuously with timestamps until you press Ctrl+C. |
| `pingt -o C:\Logs\router.txt 192.168.1.1` | Also writes a log to the file. |
| `pingt -q server01` | Shows the first reply, then only the start and end of each outage. A line at the bottom counts the runtime, sent and lost requests. |
| `pingt -m 100 server01` | Shows replies above 100 ms in cyan. |
| `pingt -q -m 100 server01` | Like `-q`, but also shows when the replies become slow and normal again. |
| `pingt server01..03` | Pings server01, server02 and server03 and shows them in one table. |
| `pingt web01+3` | Pings web01 and the next three targets, i.e. web01 to web04. |
| `pingt router 8.8.8.8 server01..02` | Pings router, 8.8.8.8, server01 and server02 and shows them in one table. |
| `pingt 192.168.1.10..14` | Pings the addresses 192.168.1.10 to 192.168.1.14. |
| `pingt 192.168.1.1..254` | Pings all addresses of a network. Press H to hide the unused ones. |
| `pingt -n 10 -6 router.company.local` | Ten requests over IPv6. |
| `pingt -f -l 1472 192.168.1.1` | Sends 1500-byte packets that must not be fragmented, to test the MTU. |

## Languages

Pingt uses the Windows display language. Supported are English and German; every other language falls back to
English. The texts are in `src/Pingt/Resources/Strings.resx` (English) and `Strings.de.resx` (German). A new
language needs a translated `Strings.<culture>.resx` next to them.

## Building from source

Requirements:

- [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0)
- For the native executable: Windows with the Visual Studio workload "Desktop development with C++" (or the
  Build Tools for Visual Studio). Native AOT cannot build a Windows executable on Linux or macOS.

Run the tests (also on Linux or macOS):

```
dotnet test src/Pingt.sln -c Release
```

Build the native executable:

```
dotnet publish src/Pingt/Pingt.csproj -c Release -r win-x64 -o publish/win-x64
```

The result is a single `pingt.exe`, including the German texts.

### Linux

Requirements: a 64-bit distribution with glibc 2.28 or newer, the .NET 11 SDK, `clang` and the development files of
zlib. The executable runs on the distribution it was built on and on newer ones.

```
dotnet publish src/Pingt/Pingt.csproj -c Release -r linux-x64 -o publish/linux-x64
sudo setcap cap_net_raw+ep publish/linux-x64/pingt
```

Linux allows pings only with the permission `cap_net_raw`, which the second command grants once. Pingt also needs the
ICU library (package `libicu` or `icu`).

`packaging/linux/package.sh` creates `.deb`, `.rpm` and `.tar.gz` packages from the executable. It needs Docker.

## License

Pingt is licensed under the [Mozilla Public License 2.0](LICENSE). You may use it privately and commercially and
ship it with your own products. If you distribute a modified version, the source code of the modified Pingt files
must remain available under the same license.

## Links

- [Website](https://www.speed-soft.de/go/pingt)
- [Release notes](https://www.speed-soft.de/go/pingt-releasenotes)
- [Contact](https://www.speed-soft.de/go/pingt-contact)
