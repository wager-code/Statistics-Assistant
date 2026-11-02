using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace MessageAssistant;
public sealed partial class MainWindow
{
 private ScrollViewer? messageScrollViewer;
 private bool syncingMessageScroll;
 private static T? VisualChild<T>(DependencyObject parent) where T:DependencyObject
 {
  if(parent is T found)return found;
  for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)if(VisualChild<T>(VisualTreeHelper.GetChild(parent,i)) is {} child)return child;
  return null;
 }
 private void MessageListLoaded(object sender,RoutedEventArgs e)
 {
  MessageList.ApplyTemplate();
  var viewer=VisualChild<ScrollViewer>(MessageList);if(viewer==messageScrollViewer)return;
  if(messageScrollViewer!=null)messageScrollViewer.ViewChanged-=MessageViewChanged;
  messageScrollViewer=viewer;if(viewer!=null)viewer.ViewChanged+=MessageViewChanged;SyncMessageScroll();
 }
 private void MessageViewChanged(object? sender,ScrollViewerViewChangedEventArgs e)=>SyncMessageScroll();
 private void MessageScrollLayoutUpdated(object? sender,object e){if(IsMessagePage){if(messageScrollViewer is null)MessageListLoaded(MessageList,new());SyncMessageScroll();}}
 private void SyncMessageScroll()
 {
  if(messageScrollViewer is not {} viewer||syncingMessageScroll)return;
  syncingMessageScroll=true;
  try{
   double maximum=Math.Max(0,viewer.ScrollableHeight);
   if(Math.Abs(MessageVerticalScrollBar.Maximum-maximum)>0.1)MessageVerticalScrollBar.Maximum=maximum;
   if(Math.Abs(MessageVerticalScrollBar.ViewportSize-viewer.ViewportHeight)>0.1)MessageVerticalScrollBar.ViewportSize=viewer.ViewportHeight;
   MessageVerticalScrollBar.LargeChange=Math.Max(46,viewer.ViewportHeight*0.9);
   if(Math.Abs(MessageVerticalScrollBar.Value-viewer.VerticalOffset)>0.1)MessageVerticalScrollBar.Value=viewer.VerticalOffset;
   MessageVerticalScrollBar.IsEnabled=maximum>0.5;
  }finally{syncingMessageScroll=false;}
 }
 private void MessageScrollValueChanged(object sender,RangeBaseValueChangedEventArgs e)
 {
  if(!syncingMessageScroll&&messageScrollViewer is {} viewer)viewer.ChangeView(null,e.NewValue,null,true);
 }
 private void MessageScrollRequested(object sender,ScrollEventArgs e)
 {
  // Native thumb/track/automation requests carry their requested offset here.
  // ValueChanged alone is insufficient for a standalone WinUI ScrollBar.
  if(!syncingMessageScroll&&messageScrollViewer is {} viewer)viewer.ChangeView(null,e.NewValue,null,true);
 }
}
