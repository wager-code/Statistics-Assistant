using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MessageAssistant;

public sealed partial class MainWindow
{
    private void RootSizeChanged(object sender, SizeChangedEventArgs e) { if (_initialized) ApplyAdaptiveLayout(); }
    private void ApplyAdaptiveLayout()
    {
        bool compact = Root.ActualWidth < 1120;
        Grid.SetColumnSpan(InputCard, compact ? 2 : 1);
        Grid.SetColumn(PreviewCard, compact ? 0 : 1);
        Grid.SetColumnSpan(PreviewCard, compact ? 2 : 1);
        Grid.SetRow(PreviewCard, compact ? 1 : 0);
        bool stacked = Root.ActualWidth < 1260;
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
