using System.Windows.Markup;

namespace OldPlayer.App.Controls;

/// <summary>{c:Tr '中文', 'English'} in XAML.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TrExtension(string zh, string en) : MarkupExtension
{
    [ConstructorArgument("zh")] public string Zh { get; set; } = zh;
    [ConstructorArgument("en")] public string En { get; set; } = en;

    public override object ProvideValue(IServiceProvider services) => Lang.Tr(Zh, En);
}
