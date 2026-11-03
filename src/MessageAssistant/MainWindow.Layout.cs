using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MessageAssistant;

public sealed partial class MainWindow
{
    private void SetInitialWindowBounds(object sender,RoutedEventArgs args)
    {
        Root.Loaded-=SetInitialWindowBounds;
        double dpi=Root.XamlRoot?.RasterizationScale??1;
        var area=Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id,Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
        int chromeWidth=Math.Max(0,AppWindow.Size.Width-(int)Math.Round(Root.ActualWidth*dpi));
        int chromeHeight=Math.Max(0,AppWindow.Size.Height-(int)Math.Round(Root.ActualHeight*dpi));
        int width=Math.Max(320,Math.Min((int)Math.Round(1200*dpi)+chromeWidth,area.Width-48));
        int height=Math.Max(320,Math.Min((int)Math.Round(800*dpi)+chromeHeight,area.Height-48));
        AppWindow.Resize(new Windows.Graphics.SizeInt32(width,height));
        AppWindow.Move(new Windows.Graphics.PointInt32(area.X+(area.Width-width)/2,area.Y+(area.Height-height)/2));
        ApplyAdaptiveLayout();
    }
    private void RootSizeChanged(object sender, SizeChangedEventArgs e) { if (_initialized) ApplyAdaptiveLayout(); }
    private void ApplyAdaptiveLayout()
    {
        // Native DIPs: resizing the window must never magnify the whole interface.
        ShellLayout.ColumnDefinitions[0].Width=new GridLength(200);
        MainWorkspace.Margin=new Thickness(16);
        PageTitle.FontSize=26;
        CompactReceptionText.FontSize=13;
        CompactReceptionButton.Margin=new Thickness(0);
        ShellHeader.Margin=new Thickness(0,0,0,12);
        DetailFooterScroll.MaxHeight=Math.Max(150,Root.ActualHeight*0.42);
        bool shortWindow=Root.ActualHeight<850;
        DetailCard.Padding=shortWindow?new Thickness(16):new Thickness(22,16,22,22);
        DetailCardGrid.RowSpacing=12;
        DetailContentStack.Spacing=12;
        DetailComparison.RowSpacing=12;
        StructuredPane.Spacing=12;
        bool wrapFilters=Root.ActualWidth<1140;
        MessageToolbar.RowSpacing=wrapFilters?10:0;
        string[] widths=wrapFilters?["*","*","*","128","0","0"]:["1.7*","*","1.25*","1.15*","0","128"];
        if(_manualEntry&&!wrapFilters)widths=["1.6*","0.9*","1.25*","1.1*","0.9*","128"];
        ReviewPlayBox.Visibility=_manualEntry?Visibility.Visible:Visibility.Collapsed;
        Grid.SetRow(ReviewPlayBox,wrapFilters?1:0);Grid.SetColumn(ReviewPlayBox,wrapFilters?3:4);
        for(int i=0;i<widths.Length;i++)MessageToolbar.ColumnDefinitions[i].Width=widths[i].EndsWith('*')?new GridLength(widths[i]=="*"?1:double.Parse(widths[i][..^1],System.Globalization.CultureInfo.InvariantCulture),GridUnitType.Star):new GridLength(double.Parse(widths[i],System.Globalization.CultureInfo.InvariantCulture));
        Grid.SetColumnSpan(MessageSearchContainer,wrapFilters?3:1);
        Grid.SetColumn(MessageExportButton,wrapFilters?3:5);
        Grid.SetRow(ReviewMarketBox,wrapFilters?1:0);Grid.SetColumn(ReviewMarketBox,wrapFilters?0:1);
        Grid.SetRow(ReviewConversationBox,wrapFilters?1:0);Grid.SetColumn(ReviewConversationBox,wrapFilters?1:2);
        Grid.SetRow(ReviewDateButton,wrapFilters?1:0);Grid.SetColumn(ReviewDateButton,wrapFilters?2:3);
        bool compact = Root.ActualWidth < 1120;
        Grid.SetColumnSpan(InputCard, compact ? 2 : 1);
        Grid.SetColumn(PreviewCard, compact ? 0 : 1);
        Grid.SetColumnSpan(PreviewCard, compact ? 2 : 1);
        Grid.SetRow(PreviewCard, compact ? 1 : 0);
        ReviewLayout.ColumnDefinitions[0].Width=new GridLength(1,GridUnitType.Star);
        ReviewLayout.ColumnDefinitions[1].Width=new GridLength(Math.Clamp((Root.ActualWidth-232)*0.32,280,380));
        bool stacked = true;
        Grid.SetColumnSpan(OriginalPane, stacked ? 2 : 1);
        Grid.SetColumn(StructuredPane, stacked ? 0 : 1);
        Grid.SetColumnSpan(StructuredPane, stacked ? 2 : 1);
        Grid.SetRow(StructuredPane, stacked ? 1 : 0);
        bool dashboardStacked = Root.ActualWidth < 1200;
        Grid.SetColumnSpan(OverviewTrendCard, dashboardStacked ? 2 : 1);
        Grid.SetColumn(OverviewCategoryCard, dashboardStacked ? 0 : 1);
        Grid.SetColumnSpan(OverviewCategoryCard, dashboardStacked ? 2 : 1);
        Grid.SetRow(OverviewCategoryCard, dashboardStacked ? 1 : 0);
        Grid.SetColumnSpan(OverviewGroupsCard, dashboardStacked ? 2 : 1);
        Grid.SetColumn(OverviewRecentCard, dashboardStacked ? 0 : 1);
        Grid.SetColumnSpan(OverviewRecentCard, dashboardStacked ? 2 : 1);
        Grid.SetRow(OverviewRecentCard, dashboardStacked ? 1 : 0);
        Grid.SetColumnSpan(OverviewStartDate, dashboardStacked ? 3 : 1);
        Grid.SetColumn(OverviewStartTime, dashboardStacked ? 3 : 1);
        Grid.SetColumn(OverviewEndDate, dashboardStacked ? 0 : 2);
        Grid.SetColumnSpan(OverviewEndDate, dashboardStacked ? 3 : 1);
        Grid.SetRow(OverviewEndDate, dashboardStacked ? 1 : 0);
        Grid.SetRow(OverviewEndTime, dashboardStacked ? 1 : 0);
    }
}
