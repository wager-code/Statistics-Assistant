using MessageAssistant.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
namespace MessageAssistant;

public sealed class MoneyLabelConverter:IValueConverter
{
 public object Convert(object value,Type targetType,object parameter,string language)=>value is decimal amount?NumberBoardCsv.Money(amount)+"元":"—";
 public object ConvertBack(object value,Type targetType,object parameter,string language)=>DependencyProperty.UnsetValue;
}
public sealed class SelectedRowBrushConverter:IValueConverter
{
 public object Convert(object value,Type targetType,object parameter,string language)=>new SolidColorBrush(value is true?Microsoft.UI.ColorHelper.FromArgb(255,225,244,236):Microsoft.UI.Colors.White);
 public object ConvertBack(object value,Type targetType,object parameter,string language)=>DependencyProperty.UnsetValue;
}
public sealed class MessageMarketLabelConverter:IValueConverter
{
 public object Convert(object value,Type targetType,object parameter,string language)=>value is MessageRecord row&&(row.Current.Items.Length>0||row.ClassificationMarket!="待确认"||row.RecognitionText.Any(char.IsDigit))?row.Current.RuleVersion==PastedBetParser.Version&&row.IsRecognized?row.ClassificationMarket+" · "+row.ClassificationPlay:row.ClassificationMarket:"—";
 public object ConvertBack(object value,Type targetType,object parameter,string language)=>DependencyProperty.UnsetValue;
}
public sealed class PendingTextVisibilityConverter:IValueConverter
{
 // A visual cue only. Never changes recognition, totals or review state.
 public object Convert(object value,Type targetType,object parameter,string language)=>value is MessageRecord row&&!row.IsRecognized&&row.RecognitionText.Any(char.IsDigit)?Visibility.Visible:Visibility.Collapsed;
 public object ConvertBack(object value,Type targetType,object parameter,string language)=>DependencyProperty.UnsetValue;
}
public sealed class ExpandedVisibilityConverter:IValueConverter
{
 public object Convert(object value,Type targetType,object parameter,string language)=>value is true?Visibility.Visible:Visibility.Collapsed;
 public object ConvertBack(object value,Type targetType,object parameter,string language)=>DependencyProperty.UnsetValue;
}
public sealed class ExpanderGlyphConverter:IValueConverter
{
 public object Convert(object value,Type targetType,object parameter,string language)=>value is true?"\uE70D":"\uE76C";
 public object ConvertBack(object value,Type targetType,object parameter,string language)=>DependencyProperty.UnsetValue;
}
