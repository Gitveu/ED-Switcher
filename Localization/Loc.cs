using System;
using Avalonia.Markup.Xaml;

namespace EDAccountSwitcher.Localization
{
    public sealed class Loc : MarkupExtension
    {
        public string Key { get; set; }

        public Loc() { }

        public Loc(string key)
        {
            Key = key;
        }

        public override object ProvideValue(IServiceProvider serviceProvider) =>
            LocalizationManager.Get(Key);
    }
}
