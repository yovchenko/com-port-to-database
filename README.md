# COM port to database

A Windows service that reads pending commands from SQL Server, sends them to configured serial ports, and stores the corresponding responses.

## How it works

1. Port settings are read from `dbo.port_config`.
2. The service periodically compares those settings with the serial ports available on Windows.
3. Each available configured port atomically claims the oldest `Pending` row from `dbo.port_data`.
4. The command is sent and one line is read as its response.
5. The row becomes `Completed`, or returns to `Pending` for another attempt. After the configured attempt limit it becomes `Failed`.

Commands left in `Processing` after an interrupted service run are recovered on the next startup. Dates written by the service use UTC.

## Requirements

- Windows with .NET Framework 4.8
- SQL Server 2019 or newer
- A 32-bit or 64-bit System DSN matching the service executable architecture
- Visual Studio 2022 or the .NET SDK for building
- Administrator access when installing or removing the Windows service

SSMS and a memory profiler are optional development tools, not runtime requirements.

## Database setup

Run [`Database.sql`](Database.sql) using SSMS or `sqlcmd`. The script creates `Com_Port` without hard-coded data-file paths and can also upgrade a database created by the earlier schema.

Example data:

```sql
INSERT dbo.port_config
    (port_name, baud_rate, data_bits, stop_bits, parity, handshake, timeout)
VALUES
    ('COM1', 9600, 8, 'One', 'None', 'None', 500);

INSERT dbo.port_data (port_name, send_data)
VALUES ('COM1', N'STATUS');
```

Create a System DSN named `Com_Port`, or change the `Com_Port` connection string in `com-port-to-database/App.config`. Because the service runs as `NetworkService` by default, grant only the required database permissions to the service identity. For a remote SQL Server this identity is normally the Windows machine account. A dedicated service account can instead be configured after installation.

The service needs `SELECT` on `dbo.port_config` and `SELECT`/`UPDATE` on `dbo.port_data`. Inserting commands can be handled by a separate application identity.

## Build and test

```powershell
dotnet restore .\com-port-to-database.sln
dotnet build .\com-port-to-database.sln --configuration Release --no-restore
dotnet test .\com-port-to-database.sln --configuration Release --no-build
```

The tests use fake serial ports and an in-memory command repository. They do not require SQL Server, an ODBC DSN, or physical COM hardware, and they do not delete database records.

## Run interactively

Running from a console is the easiest way to validate the DSN and serial-port configuration:

```powershell
.\com-port-to-database\bin\Release\net48\com-port-to-database.exe
```

Press Ctrl+C to stop it.

## Install as a Windows service

Open an elevated PowerShell prompt:

```powershell
$exe = Resolve-Path '.\com-port-to-database\bin\Release\net48\com-port-to-database.exe'
& $exe install
& $exe start
```

To remove it:

```powershell
& $exe stop
& $exe uninstall
```

Logs default to `%ProgramData%\ComPortToDatabase\Logs\service.log`.

## Configuration

The following keys are in `com-port-to-database/App.config`:

| Setting | Default | Meaning |
| --- | ---: | --- |
| `ConfigurationRefreshMilliseconds` | 5000 | How often database configuration and available ports are reconciled |
| `CommandPollMilliseconds` | 250 | Delay when a port has no pending command |
| `ShutdownTimeoutMilliseconds` | 10000 | Maximum wait for a worker to stop |
| `AbandonedCommandTimeoutMinutes` | 5 | Age at which interrupted `Processing` commands are recovered |
| `MaximumCommandAttempts` | 3 | Attempts before a command becomes `Failed` |
| `LogDirectory` | empty | Custom log directory; empty uses `%ProgramData%\ComPortToDatabase\Logs` |

## Database tables

### `dbo.port_config`

| Column | Type | Description |
| --- | --- | --- |
| `port_name` | `varchar(31)` | Primary key; `COM1` through `COM256` |
| `baud_rate` | `int` | Positive serial baud rate |
| `data_bits` | `smallint` | 5 through 8 |
| `stop_bits` | `varchar(31)` | `One`, `OnePointFive`, or `Two` |
| `parity` | `varchar(31)` | A supported `System.IO.Ports.Parity` value |
| `handshake` | `varchar(31)` | A supported `System.IO.Ports.Handshake` value |
| `timeout` | `int` | Read/write timeout in milliseconds |

### `dbo.port_data`

| Column | Type | Description |
| --- | --- | --- |
| `id` | `int` | Identity primary key and queue order |
| `port_name` | `varchar(31)` | Foreign key to `port_config` |
| `send_data` | `nvarchar(max)` | Text sent to the port; may be null for a read-only command |
| `response_data` | `nvarchar(max)` | Response read from the port |
| `response_date_time` | `datetime2(3)` | UTC completion time |
| `status` | `varchar(16)` | `Pending`, `Processing`, `Completed`, or `Failed` |
| `attempt_count` | `int` | Number of claims for processing |
| `claimed_at` | `datetime2(3)` | UTC claim time used for recovery |
| `created_at` | `datetime2(3)` | UTC insertion time |
| `last_error` | `nvarchar(2048)` | Most recent processing error |

## Troubleshooting

- **The service cannot connect:** verify that the DSN is a System DSN, its architecture matches the executable, and the service identity has SQL permissions.
- **A port is never opened:** verify that its name appears in Windows Device Manager and exactly matches `port_config.port_name`.
- **Commands become `Failed`:** inspect `last_error` and the service log, then correct the port settings or attached device before resetting the row to `Pending`.
- **No response is stored:** the current protocol expects a line terminator because it uses `SerialPort.ReadLine()`.

## Repository layout

```text
com-port-to-database/             Service implementation
com-port-to-database-unit-tests/  Hardware-free unit tests
.github/workflows/build.yml       Windows CI build and test
Database.sql                      Idempotent schema and upgrade script
```

No software license has been selected for this repository. Add an appropriate license before distributing modified builds.
