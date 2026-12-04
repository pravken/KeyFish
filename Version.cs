using System.Reflection;
using System.Runtime.InteropServices;

// App version. For a new release, change it here and add an entry to CHANGELOG.md and CHANGELOG.ru.md
[assembly: AssemblyTitle("KeyFish")]
[assembly: AssemblyProduct("KeyFish")]
[assembly: AssemblyDescription("Fixes text typed in the wrong keyboard layout")]
[assembly: AssemblyVersion("2.6.4.0")]
[assembly: AssemblyFileVersion("2.6.4.0")]
[assembly: AssemblyInformationalVersion("2.6.4")]
// Windows DLLs are loaded from System32 only, never from the folder KeyFish.exe was started in (Downloads)
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
