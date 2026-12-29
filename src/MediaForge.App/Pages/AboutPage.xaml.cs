using System.Reflection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace MediaForge.App.Pages;

public sealed partial class AboutPage : Page
{
    public AboutPage()
    {
        InitializeComponent();
        var strings = App.Services.Localization;
        var assembly = typeof(AboutPage).Assembly;
        PageTitle.Text = strings.GetString("Navigation.About");
        Logo.Source = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.png")));
        VersionText.Text = string.Format(strings.GetString("About.Version"), assembly.GetName().Version?.ToString(3));
        AuthorText.Text = strings.GetString("About.Author");
        CopyrightText.Text = assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright;
        ProjectText.Text = strings.GetString("About.Project");
        using var reader = new StreamReader(assembly.GetManifestResourceStream("MediaForge.License")!);
        var license = reader.ReadToEnd().Trim();
        LicensePanel.Header = strings.GetString("About.License") + "    " + license.Split('\n')[0].Trim();
        LicenseText.Text = license;
        ToolsTitle.Text = strings.GetString("About.Tools");
        ToolsDescription.Text = strings.GetString("About.ToolsDescription");
        ToolsLink.Content = strings.GetString("About.FFmpeg");
    }
}
