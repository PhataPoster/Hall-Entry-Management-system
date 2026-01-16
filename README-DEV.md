# Hall Entry Management System - Development Setup

## 🚀 Quick Start with Auto-Reload (RECOMMENDED)

To avoid restarting the application every time you make changes, use **dotnet watch** for auto-reload:

### Option 1: Batch File (Windows)
Double-click `start-dev.bat` in your project folder.

### Option 2: PowerShell Script
Run `.\start-dev.ps1` from PowerShell in your project folder.

### Option 3: Manual Command
```bash
dotnet watch run
```

## ✨ What is Auto-Reload?

- **dotnet watch** automatically detects file changes (.cs, .cshtml, .css, .js, etc.)
- Recompiles and restarts the application instantly
- **No need to manually stop/start after each code change**
- Perfect for rapid development and testing

## 🎯 How to Use

1. **Start once** using one of the methods above
2. **Make changes** to your code (controllers, views, models, etc.)
3. **Save the file** - dotnet watch will detect the change
4. **Wait for rebuild** - you'll see compilation messages
5. **Refresh browser** - see your changes instantly!

## 🔥 Key Benefits

- ✅ **One-time startup** - Run once, work continuously
- ✅ **Instant feedback** - Changes appear immediately
- ✅ **No manual restarts** - Automatic detection and reload
- ✅ **Better productivity** - Focus on coding, not restarting
- ✅ **Hot reload** - Faster than full application restart

## 🛠️ Troubleshooting

### Port Already in Use
If you see "address already in use":
```bash
# Stop all dotnet processes
Get-Process -Name "dotnet" -ErrorAction SilentlyContinue | Stop-Process -Force
# Then run again
dotnet watch run
```

### Watch Not Detecting Changes
- Make sure you're saving files in the correct project folder
- Check that the application is running (you should see "Waiting for a file to change")
- Some file types might not trigger reload - restart manually if needed

### Build Errors
- Fix compilation errors first
- Watch will wait until errors are resolved

## 📋 Development Workflow

```
1. Run: dotnet watch run (once)
2. Code → Save → Auto-reload → Test
3. Code → Save → Auto-reload → Test
4. ... (repeat without restarting)
```

## 🔄 Normal Run (without auto-reload)

If you prefer the old way:
```bash
dotnet run
```

But you'll need to restart manually after each change.

## 🎉 Result

**No more repetitive restarting!** Just code and save - your changes appear automatically.