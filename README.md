# Bravik POS: server

ASP.NET Core (.NET 10) API with a SQL Server database. The website is in the second repository, BravikPosClient.

| Project | What is in it |
| --- | --- |
| `POS.Web` | Controllers, login, settings, setup commands |
| `POS.Entities` | Tables, migrations and the services with the business rules |
| `POS.DTOs` | What the API receives and sends |
| `POS.Tests` | Automatic tests |

All commands below run in the folder that contains `POSBackend.slnx`.

## Set up on a new development computer

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download), [SQL Server Express](https://www.microsoft.com/sql-server/sql-server-downloads) and [Node.js 24](https://nodejs.org). Then install the database tool:

   ```
   dotnet tool install --global dotnet-ef
   ```

2. Save the connection string and a login key in user secrets. They stay on this computer and never go to GitHub:

   ```
   dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=.\SQLEXPRESS;Database=POSDB;Integrated Security=True;TrustServerCertificate=True" --project POS.Web
   dotnet run --project POS.Web -- setup-secrets
   ```

3. Create the database:

   ```
   dotnet ef database update --project POS.Entities --startup-project POS.Web
   ```

4. Trust the local HTTPS certificate once, then start the API. It listens on https://localhost:7185 and opens with Swagger, a test page for the API:

   ```
   dotnet dev-certs https --trust
   dotnet run --project POS.Web --launch-profile https
   ```

5. Start the website (README of BravikPosClient), open http://localhost:4200/signup and register your own business. Note its tenant number.

6. Stop the API (Ctrl+C). Create the permissions and make that business the platform owner. The first command only shows the changes, the second one saves them. The number is 1 on a new database; without the options the command lists all roles.

   ```
   dotnet run --project POS.Web -- setup-permissions --platform-tenant 1 --platform-role Admin
   dotnet run --project POS.Web -- setup-permissions --platform-tenant 1 --platform-role Admin --apply
   ```

7. Start the API and log in again. Add your payment methods and tick "cash" only for real cash. Without a cash method the shift and the daily closing can't count the drawer.

## After every update of the code

Back up first. Then:

```
dotnet ef database update --project POS.Entities --startup-project POS.Web
dotnet run --project POS.Web -- setup-permissions --platform-tenant <number> --platform-role <role>
```

In Visual Studio the first one is `Update-Database -Project POS.Entities -StartupProject POS.Web`. In the second one put the platform owner's tenant number and role. **They must be the right ones**: every other role loses the platform permissions. If it lists changes and they look right, run it again with `--apply`.

## Import products from Excel

Products > Import (permission `Products.Import`). Download the template, fill it, choose the file. The preview shows new, changed and wrong rows; nothing is saved until every row is correct, and then all rows are saved together. "opening stock" sets the stock of the shop you are logged in to, booked as one stock adjustment. The server reads the file itself (5 MB, 10,000 rows at most); the website's xlsx package is only used to export.

## Activity log

Every change saved through the app is written to the ActivityLog table by `ApplicationDbContext.SaveChanges`
(see `ActivityRecorder`), so new features are logged without extra code. Logins, failed logins, prices given at the
till, discounts above the limit, deleted bills, returns and permission changes have their own action.
Passwords and tokens are never written. Bill lines, stock and cash rows (`[NotLogged]`) are not logged one by one.

- Open it under Identity & Access > Activity Log. It needs the permission `ActivityLog.View`
  (run `setup-permissions --apply` once; administrators get it).
- Nobody can change or delete entries from the app. Entries older than the owner's setting
  (Company Settings, 12 months by default) are deleted a few times a day.

## Tests

```
dotnet test POS.Tests
```

Stop the API first, otherwise its files are locked. The tests start the real API on a new database named `POS_Tests_...` and delete it at the end. They never use POSDB. They look for SQL Server at `.\SQLEXPRESS`; for another server set `POS_TEST_SQL` to a connection string without a database. The login needs the right to create databases.

GitHub runs the same tests on every push: see the Actions tab.

The speed test fills a shop with 10,000 products and 100,000 sales. Opening the sales list and saving a sale must then take less than a second each. It needs several minutes and only runs when asked. SQL Server Express holds it easily. In PowerShell:

```
$env:POS_LOAD_TEST = "1"; dotnet test POS.Tests --filter SpeedTests; $env:POS_LOAD_TEST = $null
```

## Going live

One computer runs SQL Server, the API and the website. Every till opens the website in a browser.

1. On the live computer install SQL Server Express and the [ASP.NET Core 10 Runtime](https://dotnet.microsoft.com/download) (the SDK is not needed there).

2. On the development computer build both parts into one folder:

   ```
   dotnet publish POS.Web -c Release -o C:\PosLive
   ```

   In the website folder run `npm ci` and `npx ng build`, then copy everything inside `dist\pos-frontend\browser` to `C:\PosLive\wwwroot`. The API serves the website from there, so both have the same address. Copy `C:\PosLive` to the live computer.

3. On the live computer open PowerShell as administrator and set the two secrets. Use a SQL login that owns only this database, with its own password:

   ```
   $b = New-Object byte[] 48; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
   [Environment]::SetEnvironmentVariable("Jwt__Key", [Convert]::ToBase64String($b), "Machine")
   [Environment]::SetEnvironmentVariable("ConnectionStrings__DefaultConnection", "Server=.\SQLEXPRESS;Database=POSDB;User Id=...;Password=...;TrustServerCertificate=True", "Machine")
   ```

4. Create or update the live database. Make a script on the development computer and run it in SQL Server Management Studio on the live database. It can run again: it only does what is missing.

   ```
   dotnet ef migrations script --idempotent --project POS.Entities --startup-project POS.Web -o update.sql
   ```

5. Start it, also after every restart of Windows: Task Scheduler > Create Task.
   - General: "Run whether user is logged on or not".
   - Triggers: "At startup".
   - Actions: program `C:\PosLive\POS.Web.exe`, arguments `--urls http://0.0.0.0:8080`, **start in** `C:\PosLive`.
   - Settings: untick "Stop the task if it runs longer than".

6. Allow port 8080 in Windows Firewall for the private network only. The tills open `http://<name of the computer>:8080`.

7. On a new database: sign up at `/signup`, then run `.\POS.Web.exe setup-permissions --platform-tenant 1 --platform-role Admin --apply` in `C:\PosLive`.

Inside one shop network this is enough. Before anyone can reach it over the internet it needs HTTPS: put IIS or another web server with a certificate in front of it.

For a new version: back up, stop the task, replace the files except the `logs` folder, run the new `update.sql`, start the task.

### Settings

They are in `appsettings.json`, or in environment variables with `__` instead of `:`.

| Setting | Meaning |
| --- | --- |
| `ConnectionStrings:DefaultConnection` | The database. Secret. |
| `Jwt:Key` | Signs the logins. Secret. A new key logs everyone out. |
| `Cors:AllowedOrigins` | Other websites that may call the API, such as `["https://pos.example.com"]`. Empty when the API serves the website. |
| `FileLog:Folder`, `FileLog:KeepDays` | Log files: `logs` and 30 days if not set. |
| `Backup:Folder` | Where SQL Server writes backups. Its own backup folder if not set. |
| `Backup:CopyFolder` | Where every backup is copied to. See below. |

### Is it working?

- `/health` answers `Healthy`. `Degraded` means that a database update is missing, `Unhealthy` that the database does not answer.
- If a user sees "Something went wrong (Error 1A2B3C4D)", search that number in the newest file in `logs`. The details are there.

## Backups

On the Backups page turn on the daily backup. Backups on the same computer are lost with it, so set `Backup:CopyFolder` to a folder on another machine (`\\OTHERPC\PosBackups`) or to one that OneDrive or Google Drive uploads. The account that runs the API must be allowed to write there. If a copy fails, the Backups page says so.

### Restore

This replaces everything in the database with the backup. Sales made after the backup are gone.

1. Stop the API.
2. Back up the database as it is now, even if it is damaged.
3. Copy the `.bak` file into SQL Server's backup folder. In SQL Server Management Studio run:

   ```sql
   ALTER DATABASE POSDB SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
   RESTORE DATABASE POSDB FROM DISK = N'C:\...\POSDB_auto_....bak' WITH REPLACE;
   ALTER DATABASE POSDB SET MULTI_USER;
   ```

   On a new computer there is no database yet, so run only the second line. If it complains about file paths, use Databases > Restore Database > Files > "Relocate all files to folder" in Management Studio.
4. If the backup is older than the program, run the database update.
5. Start the API, open `/health`, then compare the last invoice with the last receipt on paper.

### Practise it once a month

A backup that was never restored is only a hope. Restore the newest **copy** under another name, so POSDB is not touched:

1. Management Studio > Databases > Restore Database > Device: pick the file from the copy folder. Destination database: `POSDB_Practice`. On the Files page tick "Relocate all files to folder". On the Options page untick "Take tail-log backup before restore" and leave "Overwrite the existing database" unticked.
2. Check that the newest sales are there:

   ```sql
   SELECT TOP 5 InvoiceNo, SaleDate, GrandTotal FROM POSDB_Practice.dbo.Sales ORDER BY Id DESC;
   ```
3. Delete `POSDB_Practice` and write down the date and how long it took.
