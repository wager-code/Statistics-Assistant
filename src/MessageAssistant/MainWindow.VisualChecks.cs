using MessageAssistant.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
namespace MessageAssistant;
public sealed partial class MainWindow
{
 // Explicit, fresh synthetic workspace only. No account routing, receiver or OS notifications.
 private static FrameworkElement DialogSurface(DependencyObject parent)
 {
  FrameworkElement? found=null;FrameworkElement? surface=null;double area=0;
  void Find(DependencyObject node){if(node is FrameworkElement f && f.Name is "BackgroundElement" or "ContentDialogBorder" or "DialogSpace")found=f;
   if(node is Border b && b.Background is Microsoft.UI.Xaml.Media.SolidColorBrush brush && brush.Color.A>0 && b.ActualWidth is >=500 and <=780 && b.ActualHeight>=200 && b.ActualWidth*b.ActualHeight>area){surface=b;area=b.ActualWidth*b.ActualHeight;}
   for(int i=0;i<Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(node);i++)Find(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(node,i));}
  Find(parent);return surface??found??(FrameworkElement)parent;
 }
 internal static FrameworkElement? FindVisualName(DependencyObject root,string name)
 {
  if(root is FrameworkElement f&&f.Name==name)return f;
  for(int i=0;i<Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);i++)if(FindVisualName(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root,i),name) is {} found)return found;
  return null;
 }
 internal static void AssertTabVisuals(params Microsoft.UI.Xaml.Controls.Primitives.ToggleButton[] tabs)
 {
  if(tabs.Count(x=>x.IsChecked==true)!=1)throw new InvalidOperationException("Tab selection is not exclusive");
  foreach(var tab in tabs)if(FindVisualName(tab,"TabRoot") is not Border b||b.BorderThickness.Bottom!=(tab.IsChecked==true?2:0))throw new InvalidOperationException("Stale selected tab visual");
 }

}