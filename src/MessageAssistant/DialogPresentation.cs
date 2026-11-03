using Microsoft.UI.Xaml.Controls;
namespace MessageAssistant;
// The capture hook is assigned only by the isolated --paste-workflow-smoke-dir run.
internal static class DialogPresentation
{
 internal static Func<ContentDialog,Task>? Capture { get; set; }
 internal static async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
 {
  dialog.Resources["ContentDialogMaxWidth"]=780d;
  dialog.Resources["ContentDialogMinWidth"]=600d;
  dialog.PrimaryButtonStyle=(Microsoft.UI.Xaml.Style)Microsoft.UI.Xaml.Application.Current.Resources["AccentButtonStyle"];
  var capture=Capture;
  if(capture is null)return await dialog.ShowAsync();
  var ready=new TaskCompletionSource();
  dialog.Opened+=(_,_)=>ready.TrySetResult();
  var pending=dialog.ShowAsync();
  await ready.Task;
  try{await capture(dialog);}finally{dialog.Hide();}
  return await pending;
 }
}
