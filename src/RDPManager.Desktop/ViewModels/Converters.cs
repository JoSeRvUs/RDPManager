using System.Globalization;
using Avalonia.Data.Converters;

namespace RDPManager.Desktop.ViewModels;

public static class Converters
{
    /// <summary>True when the bound section index equals the parameter ("0", "1", …): shows one dialog section.</summary>
    public static IValueConverter SectionIs { get; } =
        new FuncValueConverter<int, string, bool>((value, parameter) =>
            parameter is not null && value == int.Parse(parameter, CultureInfo.InvariantCulture));
}
