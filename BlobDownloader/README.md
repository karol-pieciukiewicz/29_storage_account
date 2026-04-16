# BlobDownloader

A .NET 10 console application that downloads specific blobs from an Azure Storage Account. The list of blobs to download is provided via a JSON configuration file. Supports two authentication methods: **RBAC** (Azure AD / Entra ID) and **Storage Account Key**.

---

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) installed
- An Azure Storage Account with at least one blob container
- Depending on the chosen authentication method:
  - **RBAC**: Azure CLI installed and logged in (`az login`), or another credential source supported by `DefaultAzureCredential`
  - **Key**: The Storage Account access key (found in Azure Portal under *Storage Account > Access keys*)

## Project Structure

```
BlobDownloader/
├── BlobDownloader.csproj      # Project file targeting .NET 10
├── Program.cs                 # Application entry point and logic
├── appsettings.sample.json    # Sample configuration (template)
├── appsettings.json           # Your actual configuration (not tracked in git)
└── README.md                  # This file
```

## NuGet Dependencies

| Package | Purpose |
|---|---|
| `Azure.Storage.Blobs` (12.27.0) | Azure Blob Storage SDK for downloading blobs |
| `Azure.Identity` (1.21.0) | Provides `DefaultAzureCredential` for RBAC authentication |

---

## Getting Started

### 1. Clone or copy the project

```bash
cd /path/to/BlobDownloader
```

### 2. Restore dependencies

```bash
dotnet restore
```

### 3. Create the configuration file

Copy the sample configuration and edit it with your values:

```bash
cp appsettings.sample.json appsettings.json
```

### 4. Edit `appsettings.json`

```json
{
  "AuthMethod": "rbac",
  "StorageAccountName": "mystorageaccount",
  "StorageAccountKey": "",
  "ContainerName": "mycontainer",
  "OutputDirectory": "downloads",
  "MaxParallelDownloads": 8,
  "Blobs": [
    "folder1/file1.txt",
    "folder2/report.pdf",
    "backup/data.csv"
  ]
}
```

See the [Configuration Reference](#configuration-reference) section below for a detailed description of each field.

### 5. Run the application

```bash
dotnet run
```

---

## Configuration Reference

| Field | Type | Required | Default | Description |
|---|---|---|---|---|
| `AuthMethod` | `string` | No | `"rbac"` | Authentication method. Accepted values: `"rbac"` or `"key"`. |
| `StorageAccountName` | `string` | **Yes** | — | The name of your Azure Storage Account (e.g. `mystorageaccount`). |
| `StorageAccountKey` | `string` | Only when `AuthMethod` is `"key"` | — | The access key for the Storage Account. Leave empty when using RBAC. |
| `ContainerName` | `string` | **Yes** | — | The name of the blob container to download from. |
| `OutputDirectory` | `string` | No | `"downloads"` | Local directory where downloaded files will be saved. Created automatically if it does not exist. |
| `MaxParallelDownloads` | `int` | No | `8` | Number of blobs downloaded concurrently. Increase for large lists (e.g. `32`), decrease if throttled by Azure. |
| `Blobs` | `string[]` | **Yes** | — | Array of blob paths (relative to the container root) to download. Supports lists of 10,000+ entries. |

---

## Authentication Methods

### Option 1: RBAC (Recommended)

Set `"AuthMethod": "rbac"` in the configuration file. The application uses `DefaultAzureCredential` from the Azure Identity library, which attempts the following credential sources in order:

1. **Environment variables** (`AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_CLIENT_SECRET`)
2. **Workload Identity** (for Kubernetes workloads)
3. **Managed Identity** (for Azure VMs, App Service, Azure Functions, etc.)
4. **Azure CLI** (`az login`) — most common for local development
5. **Azure PowerShell** (`Connect-AzAccount`)
6. **Azure Developer CLI** (`azd auth login`)
7. **Interactive browser** (if enabled)

#### Required Azure Role

Your identity (user, service principal, or managed identity) must have one of the following roles assigned on the Storage Account or container:

- **Storage Blob Data Reader** — sufficient for downloading blobs
- **Storage Blob Data Contributor** — also allows uploads and deletes
- **Storage Blob Data Owner** — full access including managing permissions

To assign a role via Azure CLI:

```bash
az role assignment create \
  --assignee <your-user-or-sp-object-id> \
  --role "Storage Blob Data Reader" \
  --scope /subscriptions/<sub-id>/resourceGroups/<rg>/providers/Microsoft.Storage/storageAccounts/<account>
```

#### Local Development Setup

```bash
# Login to Azure CLI
az login

# Verify your account
az account show
```

### Option 2: Storage Account Key

Set `"AuthMethod": "key"` and provide the key in `StorageAccountKey`:

```json
{
  "AuthMethod": "key",
  "StorageAccountName": "mystorageaccount",
  "StorageAccountKey": "your-base64-encoded-access-key-here",
  "ContainerName": "mycontainer",
  "Blobs": ["file.txt"]
}
```

To find your Storage Account key:

1. Go to the **Azure Portal**
2. Navigate to your **Storage Account**
3. Under **Security + networking**, select **Access keys**
4. Copy **key1** or **key2**

Or via Azure CLI:

```bash
az storage account keys list \
  --account-name mystorageaccount \
  --resource-group myresourcegroup \
  --query "[0].value" -o tsv
```

> **Security note**: Storage Account keys grant full access to all data in the account. Do not commit `appsettings.json` to source control. Add it to `.gitignore`.

---

## Output Behavior

- All blobs are downloaded in parallel (controlled by `MaxParallelDownloads`). A single progress line overwrites itself in place — the terminal stays clean even with 10,000+ blobs.
- Downloaded files are saved to the `OutputDirectory` (default: `downloads/`).
- The blob's virtual directory structure is preserved locally. For example, a blob at `folder1/subfolder/file.txt` is saved to `downloads/folder1/subfolder/file.txt`.
- Subdirectories are created automatically.
- If a blob fails to download (e.g. not found, permission denied), the download continues for all remaining blobs. All failures are collected and printed together as a summary at the end.

### Tuning `MaxParallelDownloads` for large lists

| Workers | When to use |
|---|---|
| `4–8` | Default; safe for most environments |
| `16–32` | Fast network, large files, high-throughput scenarios |
| `64+` | Many small files on a very fast link; watch for throttling |

If you see `429 TooManyRequests` or `503 ServerBusy` errors, reduce this value.

---

## Exit Codes

| Code | Meaning |
|---|---|
| `0` | All blobs downloaded successfully |
| `1` | Configuration error (missing file, invalid settings) |
| `2` | Partial failure (some blobs failed to download) |

---

## Example Output

```
Auth: RBAC (DefaultAzureCredential)
Storage Account : mystorageaccount
Container       : mycontainer
Output directory: /path/to/BlobDownloader/downloads
Blobs to download: 10000
Parallel workers : 8
------------------------------------------------------------
  [  9998/10000] OK      backup/data.csv
------------------------------------------------------------
Done. Succeeded: 9999, Failed: 1

Failed blobs:
  folder2/report.pdf  (404 - BlobNotFound)
```

The progress line updates in place (overwriting itself) so the terminal stays clean even with 10,000+ blobs.

---

## Troubleshooting

### "Configuration file 'appsettings.json' not found"

Make sure you run `dotnet run` from the `BlobDownloader/` directory (where the `.csproj` file is), and that `appsettings.json` exists there.

### 403 Forbidden / AuthorizationPermissionMismatch (RBAC)

Your identity does not have the required role. Assign at least **Storage Blob Data Reader** on the storage account or container. Note: the classic **Reader** or **Contributor** roles on the resource do NOT grant data-plane access to blobs.

### 404 BlobNotFound

The blob path in your `Blobs` list does not exist in the container. Verify the exact path (case-sensitive) using:

```bash
az storage blob list --account-name <account> --container-name <container> --output table
```

### DefaultAzureCredential authentication failed

Ensure you are logged in:

```bash
az login
az account show
```

If running inside a CI/CD pipeline or Azure VM, ensure Managed Identity or environment-based credentials are properly configured.

### 429 TooManyRequests / 503 ServerBusy

Azure is throttling the requests. Reduce `MaxParallelDownloads` in `appsettings.json` (try halving the current value). The failed blobs are listed at the end — re-run the tool with only those paths to retry them.

### Connection timeout or DNS resolution failure

Verify the Storage Account name is correct and that your network can reach `<account>.blob.core.windows.net`. Check firewalls, VPN, and the Storage Account's network access rules (under *Networking* in the portal).

---

## Building a Standalone Executable

To publish a self-contained single-file executable:

```bash
# For macOS (Apple Silicon)
dotnet publish -c Release -r osx-arm64 --self-contained -p:PublishSingleFile=true

# For macOS (Intel)
dotnet publish -c Release -r osx-x64 --self-contained -p:PublishSingleFile=true

# For Windows
dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true

# For Linux
dotnet publish -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true
```

The output binary will be in `bin/Release/net10.0/<runtime>/publish/`.

---

## Security Recommendations

- **Do not commit** `appsettings.json` to version control — it may contain Storage Account keys.
- Add the following to your `.gitignore`:
  ```
  appsettings.json
  downloads/
  ```
- **Prefer RBAC** over Storage Account keys whenever possible. RBAC allows fine-grained access control, auditing, and does not require sharing secrets.
- If you must use keys, consider loading the key from an environment variable or Azure Key Vault instead of a plain-text config file.
