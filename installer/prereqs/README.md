# Installer prerequisites

`TropascapeSetup.iss` can bundle the SQL Server engine so the installer works on a fresh PC.

## What to put here

Place the x64 SQL Server LocalDB installer in this folder as:

    installer\prereqs\SqlLocalDB.msi

Use the LocalDB MSI from SQL Server 2022 or 2019 Express (x64).

## How it is used

- At compile time, `TropascapeSetup.iss` bundles `SqlLocalDB.msi` only if this file exists.
- At install time, the MSI runs silently only when neither SQLEXPRESS nor LocalDB is already registered on the PC.
- `build-release.ps1` downloads the file automatically if it is missing and `$SqlLocalDbUrl` is set in that script. If the download is not configured or fails, the script prints a warning and builds the installer without LocalDB. Such an installer only works on PCs that already have SQL Server.

## Notes

- Do not commit the `.msi` to source control if it is large. Add it to `.gitignore` if needed.
- The installer runs with administrator rights (`PrivilegesRequired=admin`) so the LocalDB install can complete silently.
