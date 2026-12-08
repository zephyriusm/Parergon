using System.Reflection;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Settings;

public sealed class AboutViewModel : ViewModelBase
{
    private static readonly Assembly ApplicationAssembly = typeof(AboutViewModel).Assembly;

    public string ProductName
    {
        get;
    } =
        ApplicationAssembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product ?? "Parergon";

    public string Version
    {
        get;
    } =
        ApplicationAssembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? ApplicationAssembly.GetName().Version?.ToString(3)
        ?? string.Empty;

    public string AuthorName => "zephyriusm";

    public string Copyright
    {
        get;
    } =
        ApplicationAssembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright ?? string.Empty;

    public string LicenseName => "GPL v3.0";

    public Uri LicenseUri
    {
        get;
    } = new("https://www.gnu.org/licenses/gpl-3.0.html");

    public string FeedbackEmail => "zephyriusm@gmail.com";

    public Uri FeedbackUri
    {
        get;
    } = new("mailto:zephyriusm@gmail.com");

    public Uri ProjectRepositoryUri
    {
        get;
    } = new("https://github.com/zephyriusm/Parergon");

    public Uri ThirdPartyNoticesUri
    {
        get;
    } =
        new("https://github.com/zephyriusm/Parergon/blob/main/THIRD_PARTY_NOTICES.md");
}
