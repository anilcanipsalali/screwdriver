using System;
using System.Windows.Markup;
using Screwdriver.Core;

namespace Screwdriver
{
    /// <summary>XAML metinleri: Text="{l:Localize 'Ayarlar'}". Dil değişince pencere yeniden açılır.</summary>
    [MarkupExtensionReturnType(typeof(string))]
    public sealed class LocalizeExtension : MarkupExtension
    {
        public LocalizeExtension(string text) => Text = text;

        [ConstructorArgument("text")]
        public string Text { get; set; }

        public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Text);
    }
}
