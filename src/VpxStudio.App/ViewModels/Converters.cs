using System.Globalization;
using Avalonia.Data.Converters;

namespace VpxStudio.App.ViewModels;

public static class Converters
{
    /// <summary>Section headings are set in capitals.</summary>
    public static readonly IValueConverter Upper =
        new FuncValueConverter<string?, string?>(text => text?.ToUpper(CultureInfo.CurrentCulture));
}
