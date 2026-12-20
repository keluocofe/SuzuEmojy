using System.Reflection;

namespace SuzuEmojy.Windows;

// The shared runtime only needs AboutPage.InstalledVersion (for resource
// package manifests). The WinUI About UI is implemented separately.
internal static class AboutPage
{
    internal static readonly string InstalledVersion =
        (typeof(AboutPage).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "2.1.2")
        .Split('+')[0];
}
