using System.Windows.Markup;
using DLSSUpdater.Core;

namespace DLSSUpdater.Views;

/// <summary><c>{v:Loc Key}</c>: the text of a resource key in the language chosen at start.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class LocExtension(string key) : MarkupExtension
{
    public string Key { get; set; } = key;

    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.T(Key);
}
