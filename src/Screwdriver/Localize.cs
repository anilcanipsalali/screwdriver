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

    /// <summary>Bağlantısı olmayan düğmeyi devre dışı bırakır.</summary>
    public sealed class NotNull : System.Windows.Data.IValueConverter
    {
        public static readonly NotNull Converter = new NotNull();
        public object Convert(object? value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => value != null;
        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
    }
}
