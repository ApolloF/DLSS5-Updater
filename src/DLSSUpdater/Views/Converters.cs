using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using DLSSUpdater.Core;
using DLSSUpdater.ViewModels;

namespace DLSSUpdater.Views;

/// <summary>Visible when the value is non-null (or null with ConverterParameter=invert).</summary>
public sealed class NullToVisibility : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var visible = value is not null && (value is not string s || s.Length > 0);
        if (parameter as string == "invert") visible = !visible;
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class InverseBoolToVisibility : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class StateToBrush : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value is RowState s ? s switch
        {
            RowState.Current => "Accent",
            RowState.Update => "Warn",
            RowState.Missing => "Danger",
            _ => "Dim",
        } : "Dim";
        return (Brush)Application.Current.Resources[key];
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>The colour of a state dot as words, for tooltips and screen readers.</summary>
public sealed class StateToText : IValueConverter
{
    public static string Describe(RowState state) => state switch
    {
        RowState.Current => Loc.T("Up_to_date_2"),
        RowState.Update => Loc.T("Update_available"),
        RowState.Missing => Loc.T("Not_available_2"),
        _ => Loc.T("Not_applicable"),
    };

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Describe(value is RowState s ? s : RowState.None);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>HelpTopics id -> tooltip text (plus a hint that the ⓘ opens the guide).</summary>
public sealed class HelpTip : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        HelpTopics.Tip(value as string) + Loc.T("Click_for_the_guide");

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Visible when the bound string equals ConverterParameter.</summary>
public sealed class EqualsToVisibility : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Equals(value as string, parameter as string) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Checks a RadioButton when the bound string equals ConverterParameter.</summary>
public sealed class EqualsToBool : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Equals(value as string, parameter as string);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? parameter! : Binding.DoNothing;
}
