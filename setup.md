# dotnet-katas — setup commands

Bootstrap log for a fresh Ubuntu 24.04 machine. Every install command used to get this project running lives here so it can be replayed.

## 1. Install .NET 9 SDK (apt via Microsoft repo)

```bash
# Add Microsoft package signing key + repo for Ubuntu 24.04
wget https://packages.microsoft.com/config/ubuntu/24.04/packages-microsoft-prod.deb -O /tmp/packages-microsoft-prod.deb
sudo dpkg -i /tmp/packages-microsoft-prod.deb
rm /tmp/packages-microsoft-prod.deb

# Refresh apt index and install the SDK
sudo apt update
sudo apt install -y dotnet-sdk-9.0

# Verify
dotnet --version
dotnet --list-sdks
```

Uninstall (if needed):

```bash
sudo apt remove -y dotnet-sdk-9.0
sudo apt remove -y packages-microsoft-prod
```

## 2. Disable .NET telemetry (optional but recommended for local dev)

```bash
echo 'export DOTNET_CLI_TELEMETRY_OPTOUT=1' >> ~/.bashrc
echo 'export DOTNET_NOLOGO=1' >> ~/.bashrc
source ~/.bashrc
```

## 3. Scaffold the solution (run once from `dotnet-katas/` root)

```bash
cd ~/lab/katas/dotnet-katas

# Solution
dotnet new sln -n dotnet-katas

# Library projects
dotnet new classlib -n Katas.Core   -o src/Katas.Core   -f net9.0
dotnet new classlib -n Katas.Runner -o src/Katas.Runner -f net9.0

# Blazor Server web
dotnet new blazor   -n Katas.Web    -o src/Katas.Web    -f net9.0 --interactivity Server --empty

# Test project
dotnet new xunit    -n Katas.Web.Tests -o tests/Katas.Web.Tests -f net9.0

# Attach all to the solution
dotnet sln add src/Katas.Core/Katas.Core.csproj
dotnet sln add src/Katas.Runner/Katas.Runner.csproj
dotnet sln add src/Katas.Web/Katas.Web.csproj
dotnet sln add tests/Katas.Web.Tests/Katas.Web.Tests.csproj

# Project refs
dotnet add src/Katas.Runner/Katas.Runner.csproj       reference src/Katas.Core/Katas.Core.csproj
dotnet add src/Katas.Web/Katas.Web.csproj             reference src/Katas.Core/Katas.Core.csproj
dotnet add src/Katas.Web/Katas.Web.csproj             reference src/Katas.Runner/Katas.Runner.csproj
dotnet add tests/Katas.Web.Tests/Katas.Web.Tests.csproj reference src/Katas.Core/Katas.Core.csproj

# Nuget packages
dotnet add src/Katas.Core/Katas.Core.csproj package Markdig
dotnet add src/Katas.Core/Katas.Core.csproj package YamlDotNet

# Build + test
dotnet restore
dotnet build
dotnet test
```

## 4. Run the site

```bash
cd ~/lab/katas/dotnet-katas
dotnet run --project src/Katas.Web
# default: http://localhost:5000
```

## 5. Add a new kata (content workflow)

```bash
# From dotnet-katas/ root:
KATA_DIR=katas/core/006-my-new-kata
mkdir -p "$KATA_DIR"
dotnet new classlib -n Solution -o "$KATA_DIR/Solution" -f net9.0
dotnet new classlib -n Starter  -o "$KATA_DIR/Starter"  -f net9.0
dotnet new xunit    -n Tests    -o "$KATA_DIR/Tests"    -f net9.0
dotnet add "$KATA_DIR/Tests/Tests.csproj" reference "$KATA_DIR/Solution/Solution.csproj"
# Author README.md with the YAML frontmatter + sections (see CLAUDE.md)
```
