using System.Globalization;
using System.Text.Json;
using MessageAssistant.Core;
using MessageAssistant.Storage;
using MessageAssistant.Receiving;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace MessageAssistant;

public sealed partial class MainWindow : Window
{
    private readonly MessageStore? _store;
    private readonly MessageService? _service;
    private readonly Func<bool> _accountGrant;
    private readonly IWeChatProcessLocator _clientLocator;
    private bool _initialized, _demoLoading;
    private MessageOrigin _inputOrigin = MessageOrigin.ManualInput;
    private string _page = "overview";
    private string? _selectedId, _lastSavedId, _ruleId;
    private int? _selectedRevision;
    private string _editorCategory = "", _editorNumbers = "", _editorAmount = "";
    private string? _syntheticText, _previewContext;
    private int _editorKind;
    private IReadOnlyList<MessageRecord> _shown = [];

    public MainWindow(string? dataDirectory, string? startupError = null,bool enableLiveReceiver=true,string? accountDatabasePath=null,Func<bool>? accountGuard=null,AccountKey? accountKey=null,IWeChatProcessLocator? clientLocator=null,bool manualEntry=false)
    {
        _manualEntry=manualEntry;
        _accountGrant=accountGuard??(()=>!enableLiveReceiver);
        _clientLocator=clientLocator??new WeChatProcessLocator();
        if (dataDirectory is not null)
        {
            string database=accountDatabasePath??Path.Combine(dataDirectory,"messages.db");
            if(!string.Equals(Path.GetDirectoryName(Path.GetFullPath(database)),Path.GetFullPath(dataDirectory).TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("账号数据库必须位于当前数据目录。");
            _store = new MessageStore(database,accountKey);
            _service = new MessageService(_store);
        }
        InitializeComponent();
        MonitorPage.SetClientLocator(_clientLocator);
        Title = "统计助手";
        Closed += (_,_) => {messageFilterTimer.Stop();ReceivePage.Shutdown();MonitorPage.Shutdown();AuditPage.Shutdown();};
        AuditPage.Changed += () => { UpdateCounts(); };
        AuditPage.OpenRecord += (message,filter) => OpenOverviewRecords("all",filter,message);
        AuditPage.ExportRequested += (snapshot,extension) => _ = ExportAuditAsync(snapshot,extension);
        MonitorPage.DiagnosticsRequested += () => SelectPage("receive");
        MonitorPage.OpenRecords += target=>OpenOverviewRecords("all",new(null,"会话："+target.Heading,target.TargetId));
        Root.Loaded+=SetInitialWindowBounds;
        _initialized = true;
        DispatcherQueue.TryEnqueue(ApplyAdaptiveLayout);
        DatabasePathText.Text = "当前数据库：" + (_store?.DatabasePath ?? "无法打开");
        InitializeOverview();
        if (_store is not null) {MonitorPage.SetAccountGuard(_accountGrant);MonitorPage.Configure(_store); UpdateCounts(); RefreshRules(); ShowPage("overview"); }
        if (startupError is not null) Show(startupError, true);
        if(!_manualEntry)InitializeAlerts();
        InitializeGroupReception(enableLiveReceiver&&accountDatabasePath!=null&&accountGuard!=null&&accountKey!=null);
        if(_manualEntry)ConfigureManualEntry();
    }
    private MessageStore Store => _store ?? throw new InvalidOperationException("数据库未打开，请将完整程序文件夹放到可写目录后重启。");
    private MessageService Service => _service ?? throw new InvalidOperationException("识别服务未初始化。");
    private void Show(string text, bool error = false)
    {
        Notice.Title = error ? "操作未完成" : "消息识别助手";
        Notice.Message = text; Notice.Severity = error ? InfoBarSeverity.Error : InfoBarSeverity.Informational; Notice.IsOpen = true;
    }
    private void Run(Action action)
    {
        try { action(); }
        catch (Exception ex) { Show(ex is ArgumentException or InvalidOperationException ? ex.Message : $"操作失败（0x{ex.HResult:X8}）；请检查数据目录权限或可用空间。", true); }
    }
    private bool _selectingPage;
    private string WorkspaceRoot(string page)=>page is "recognized" or "unknown" or "audit"?"messages":page is "parser" or "rules" or "data" or "alerts" or "receive" or "settings"?"settings":page=="input"&&!_manualEntry?"overview":page;
    private void NavigationChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized || _selectingPage || Navigation.SelectedItem is not ListBoxItem item) return;
        string root=item.Tag?.ToString()??"overview";
        // WinUI can deliver SelectionChanged after SelectPage has released its
        // synchronous guard. Keep the chosen child route in that same workspace.
        if(root==WorkspaceRoot(_page))return;
        ShowPage(root);
    }
    private void SelectPage(string page)
    {
        if(_manualEntry&&page=="input")page="overview";
        page=page=="settings"?"parser":page;
        string root=WorkspaceRoot(page);
        var item=Navigation.Items.OfType<ListBoxItem>().Single(i=>i.Tag?.ToString()==root);
        _selectingPage=true;try{Navigation.SelectedItem=item;}finally{_selectingPage=false;}
        ShowPage(page);
    }
    private void WorkspaceRouteClick(object sender,RoutedEventArgs e){if(sender is FrameworkElement element && element.Tag is string route)SelectPage(route);}
    private void ShowPage(string page)
    {
        if(_manualEntry&&page=="input")page="overview";
        if (_page != page) Notice.IsOpen = false;
        _page = page=="settings"?"parser":page;
        MessageWorkspace.Visibility=IsMessagePage||_page=="audit"?Visibility.Visible:Visibility.Collapsed;
        SettingsWorkspace.Visibility=_page is "parser" or "alerts" or "rules" or "data" or "receive"?Visibility.Visible:Visibility.Collapsed;
        SettingsNavigationMenu.Visibility=_page is "parser" or "alerts" or "rules" or "data" or "receive"?Visibility.Visible:Visibility.Collapsed;
        ParserPage.Visibility=_page=="parser"?Visibility.Visible:Visibility.Collapsed;ParserSettingsTab.IsChecked=_page=="parser";
        AllMessagesTab.IsChecked=_page=="messages";RecognizedMessagesTab.IsChecked=_page=="recognized";UnknownMessagesTab.IsChecked=_page=="unknown";AuditMessagesTab.IsChecked=_page=="audit";
        AlertSettingsTab.IsChecked=_page=="alerts";DataSettingsTab.IsChecked=_page=="data";RuleSettingsTab.IsChecked=_page=="rules";ReceiveSettingsTab.IsChecked=_page=="receive";
        OverviewPage.Visibility = _page == "overview" ? Visibility.Visible : Visibility.Collapsed;
        if(_manualDashboard!=null)_manualDashboard.Visibility=_page=="overview"?Visibility.Visible:Visibility.Collapsed;
        GlobalStatsStrip.Visibility = Visibility.Collapsed;
        MessageCounts.Visibility=Visibility.Collapsed;CaptureCounts.Visibility=IsMessagePage?Visibility.Collapsed:Visibility.Visible;
        PageSubtitle.Visibility=_page=="monitors"?Visibility.Visible:Visibility.Collapsed;
        SidebarBrand.Visibility=Visibility.Visible;
        MainContentRegion.Background=new Microsoft.UI.Xaml.Media.SolidColorBrush(IsMessagePage?Microsoft.UI.Colors.White:Microsoft.UI.ColorHelper.FromArgb(255,245,247,246));
        foreach(var nav in Navigation.Items.OfType<ListBoxItem>())
        {
            bool chosen=ReferenceEquals(nav,Navigation.SelectedItem);
            nav.Foreground=new Microsoft.UI.Xaml.Media.SolidColorBrush(chosen?Microsoft.UI.ColorHelper.FromArgb(255,0,134,93):Microsoft.UI.ColorHelper.FromArgb(255,17,24,39));
            if(nav.Content is StackPanel stack)foreach(var label in stack.Children.OfType<TextBlock>()){label.Foreground=nav.Foreground;label.FontWeight=chosen?Microsoft.UI.Text.FontWeights.SemiBold:Microsoft.UI.Text.FontWeights.Normal;}
        }
        ApplyAdaptiveLayout();
        InputPage.Visibility = _page == "input" ? Visibility.Visible : Visibility.Collapsed;
        ReviewPage.Visibility = IsMessagePage ? Visibility.Visible : Visibility.Collapsed;
        RulesPage.Visibility = _page == "rules" ? Visibility.Visible : Visibility.Collapsed;
        DataPage.Visibility = _page == "data" ? Visibility.Visible : Visibility.Collapsed;
        ReceivePage.Visibility = _page == "receive" ? Visibility.Visible : Visibility.Collapsed;
        MonitorPage.Visibility = _page == "monitors" ? Visibility.Visible : Visibility.Collapsed;
        WeChatAccountsPage.Visibility=_page=="accounts"?Visibility.Visible:Visibility.Collapsed;
        AuditPage.Visibility = _page == "audit" ? Visibility.Visible : Visibility.Collapsed;
        AlertPage.Visibility=_page=="alerts"?Visibility.Visible:Visibility.Collapsed;
        if(_page=="accounts"){PageTitle.Text="微信账号";return;}
        if(_page=="parser"){PageTitle.Text="解析设置";if(_store!=null)ParserPage.Configure(Store);ParserPage.UsePastedRules(_manualEntry);return;}
        if(_page=="alerts"){GlobalStatsStrip.Visibility=Visibility.Collapsed;PageTitle.Text="设置";PageSubtitle.Text="按规则提醒，静音仍保留记录。";AlertPage.Refresh();return;}
        if (_page=="audit") { GlobalStatsStrip.Visibility=Visibility.Collapsed; PageTitle.Text="消息核对"; PageSubtitle.Text="区分机器识别、人工复核与报告状态，保留原始依据。"; if(_store is not null)AuditPage.Configure(Store,_overviewSnapshot?.Filter ?? new(OverviewTime.Day(OverviewTime.LocalNow.Date),"今天")); return; }
        if(_page=="monitors"){MonitorPage.RefreshSavedList();GlobalStatsStrip.Visibility=Visibility.Collapsed;PageTitle.Text="监控名单";PageSubtitle.Text="仅接收已开启对象的新消息。";return;}
        if (_page=="receive") { GlobalStatsStrip.Visibility=Visibility.Collapsed;PageTitle.Text="高级接收诊断";PageSubtitle.Text="实验和故障排查工具，日常接收无需操作。";return; }
        PageTitle.Text = _page switch { "overview" => "统计总览", "messages" => "消息记录", "recognized" => "消息记录", "unknown" => "消息记录", "rules" => "分类规则", "data" => "本地数据", _ => "输入识别" };
        PageSubtitle.Text = _page switch
        {
            "overview" => "按时间查看已保存消息、分类与复核状态。",
            "messages" => "查看全部已保存消息，可从总览带入时间范围。",
            "recognized" => "对照原文和逐项结果抽查；自动识别与人工确认分别标记。",
            "unknown" => "每条消息都保留，无法明确识别的内容由你判断。",
            "rules" => "规则可解释，纠正可追溯；同文经验不会套用到其他号码或金额。",
            "data" => "本机保存、手动导出、备份与清空。",
            _ => "输入原文，看看能否识别；确认后再保存。"
        };
        if(_manualEntry&&_page=="overview")PageTitle.Text="登记与统计";
        if (_page == "overview") _ = RefreshOverviewAsync();
        else Run(() => { UpdateCounts(); if (IsMessagePage) RefreshMessages(); if (_page == "rules") RefreshRules(); });
    }
    private bool IsMessagePage => _page is "messages" or "recognized" or "unknown";
    private void NavigateTo(MessageRecord message)
    {
        SearchBox.Text = "";
        if (!ConversationFilter.Matches(message.GroupName,message.NativeIdentity?.RoomId,GroupSearchBox.Text,message.ManualSessionId)) GroupSearchBox.Text = "";
        if ((_reviewWindow is not null && !_reviewWindow.Contains(message.CreatedAt)) || (!_reviewIncludeSynthetic && message.Origin == MessageOrigin.Synthetic)) ResetReviewScope();
        if (message.ReviewStatus != ReviewStatus.Unreviewed) _reviewPendingOnly = false;
        _selectedId = message.Id;
        SelectPage(message.IsRecognized ? "recognized" : "unknown");
        RefreshMessages(message.Id);
    }
    private void InputTextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_initialized || _demoLoading) return;
        UpdateInputState();
    }
    private void InputContextChanged(object sender, TextChangedEventArgs e) { if (_initialized && !_demoLoading){ if(_manualEntry)ManualGroupChanged();UpdateInputState();} }
    private void InputModeChanged(object sender, SelectionChangedEventArgs e) { if (_initialized && !_demoLoading) UpdateInputState(); }
    private string InputContext => JsonSerializer.Serialize(new { InputText.Text, Group = InputGroup.Text, Mode = InputMode.SelectedIndex, Origin = _inputOrigin });
    private void UpdateInputState()
    {
        if (_syntheticText is not null && InputText.Text != _syntheticText) _syntheticText = null;
        _inputOrigin = _syntheticText == InputText.Text ? MessageOrigin.Synthetic : MessageOrigin.ManualInput;
        InputSource.Text = _inputOrigin == MessageOrigin.Synthetic ? "来源：演示数据" : "来源：手动输入";
        if (_previewContext == InputContext) return;
        _pasteDraft=null;
        PreviewCategory.Text = "输入已修改，等待重新识别";
        PreviewEvidence.Text = "结果尚未对应当前文本，请点击识别预览或识别并保存。";
        PreviewWarnings.Text = ""; PreviewItems.ItemsSource = null;
        BatchResultList.ItemsSource = null; BatchResultList.Visibility = Visibility.Collapsed;
        PreviewTableHeader.Visibility = Visibility.Collapsed; PreviewEmpty.Visibility = Visibility.Visible;
        PreviewEmptyTitle.Text = "等待重新识别"; PreviewEmptyDetail.Text = "输入或群组修改后，请重新核对结果";
    }
    private void DisplayPreview(Recognition result)
    {
        PreviewCategory.Text = result.Summary + (result.Items.Length == 0 ? "" : " · " + MessageClassification.Market(result));
        PreviewEvidence.Text = $"方式：{MethodName(result.Method)}\n{result.Evidence}";
        PreviewWarnings.Text = string.Join("\n", result.Warnings);
        PreviewItems.ItemsSource = result.Items;
        _previewContext = InputContext;
        BatchResultList.ItemsSource = null; BatchResultList.Visibility = Visibility.Collapsed;
        PreviewTableHeader.Visibility = result.Items.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        PreviewEmpty.Visibility = result.Items.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        PreviewEmptyTitle.Text = result.IsRecognized ? "已按规则分类" : "等待人工判断";
        PreviewEmptyDetail.Text = result.IsRecognized ? "这个类别没有号码金额字段" : "保存到未归类，原文会完整保留";
    }
    private void DisplayBatch(IReadOnlyList<BatchPreview> results)
    {
        PreviewCategory.Text = $"已识别 {results.Count(r => r.Result.IsRecognized)} / 共 {results.Count} 条";
        PreviewEvidence.Text = "每个非空行作为独立消息，下方逐条保留原文和识别结果。";
        PreviewWarnings.Text = results.Any(r => !r.Result.IsRecognized) ? "未识别的行仍会保存到未归类，不会丢弃。" : "识别结果仍需人工抽查。";
        PreviewItems.ItemsSource = null; PreviewTableHeader.Visibility = Visibility.Collapsed; PreviewEmpty.Visibility = Visibility.Collapsed;
        BatchResultList.ItemsSource = results; BatchResultList.Visibility = Visibility.Visible; _previewContext = InputContext;
    }
    private static string MethodName(RecognitionMethod method) => method switch
    { RecognitionMethod.NumberAndAmount => "号码与单项金额格式", RecognitionMethod.KeywordRule => "关键词规则", RecognitionMethod.HumanMemory => "同群同文人工经验", RecognitionMethod.Manual => "人工指定", _ => "未能识别" };
    private void PreviewClick(object sender, RoutedEventArgs e) => Run(() =>
    {
        if(_manualEntry){PreviewPasteInput();return;}
        if (InputMode.SelectedIndex == 1) DisplayBatch(Service.PreviewLines(InputText.Text, InputGroup.Text, _inputOrigin));
        else DisplayPreview(Service.Preview(InputText.Text, InputGroup.Text, _inputOrigin));
        Show("预览完成，尚未保存。请逐项核对；无法识别的内容可以保存到未归类。");
    });
    private async void SubmitClick(object sender, RoutedEventArgs e)
    {
      if(_manualEntry){await CommitPasteInputAsync();return;}
      Run(() =>
    {
        if (InputMode.SelectedIndex == 1)
        {
            var previews = Service.PreviewLines(InputText.Text, InputGroup.Text, _inputOrigin);
            var results = Service.SubmitLines(InputText.Text, InputGroup.Text, _inputOrigin);
            _lastSavedId = results.Last().Message.Id;
            DisplayBatch(results.Select((r, i) => new BatchPreview(previews[i].Line, previews[i].RawText, r.Message.Current)).ToArray());
            UpdateCounts(); Show($"批量处理 {results.Count} 条，新保存 {results.Count(r => !r.Duplicate)} 条，重复 {results.Count(r => r.Duplicate)} 条；未归类内容同样保留。");
            return;
        }
        var result = Service.Submit(InputText.Text, InputGroup.Text, _inputOrigin);
        _lastSavedId = result.Message.Id; DisplayPreview(result.Message.Current); UpdateCounts();
        Show(result.Duplicate ? "相同群组、原文与来源的记录已存在，未重复保存；保留原有复核结果。可用“识别预览”测试当前规则。" :
            $"已保存到“{(result.Message.IsRecognized ? "已识别消息" : "未归类消息")}”。原文已保留。");
    });
    }
    private void DemoClick(object sender, RoutedEventArgs e)
    {
        _demoLoading = true;
        InputGroup.Text = "演示群组"; InputText.Text = "01.02.03.各\n10";
        InputMode.SelectedIndex = 0; _syntheticText = InputText.Text;
        _inputOrigin = MessageOrigin.Synthetic; _demoLoading = false;
        InputSource.Text = "来源：演示数据（编辑后改为手动输入）";
        PreviewClick(sender, e);
    }
    private void OpenLastClick(object sender, RoutedEventArgs e) => Run(() =>
    {
        var message = _lastSavedId is null ? null : Store.Find(_lastSavedId);
        if (message is null) throw new InvalidOperationException("请先识别并保存一条消息。");
        NavigateTo(message);
    });
    private void UpdateCounts()
    {
        var counts = IsMessagePage ? Store.Stats(_reviewWindow, _reviewIncludeSynthetic, GroupSearchBox.Text, SearchBox.Text) : Store.Stats();
        GlobalTotalLabel.Text = IsMessagePage && (_reviewScopeName is not null || GroupSearchBox.Text.Length > 0 || SearchBox.Text.Length > 0) ? "范围内消息" : "全部消息";
        TotalCount.Text = counts.Total.ToString(); RecognizedCount.Text = counts.Recognized.ToString();
        UnknownCount.Text = counts.Unclassified.ToString(); PendingCount.Text = counts.PendingReview.ToString();
        MessageCounts.Text=$"共 {counts.Total} 条 · 已识别 {counts.Recognized} · 待处理 {counts.Unclassified}";
    }
    private void RefreshMessages(string? preferred = null)
    {
        preferred ??= _selectedId;
        var filter=MessageFilter();
        var rows=Store.Query(query:SearchBox.Text,group:GroupSearchBox.Text,limit:-1,window:_reviewWindow,includeSynthetic:_reviewIncludeSynthetic).Where(x=>MessageClassification.Matches(x,filter)).ToArray();
        SyncMessageControls(rows);
        _shown=rows.Where(x=>(_page!="recognized"||x.IsRecognized)&&(_page!="unknown"||!x.IsRecognized)&&(!_reviewPendingOnly||x.IsRecognized&&x.ReviewStatus==ReviewStatus.Unreviewed)).ToArray();
        BindMessagePage(preferred);
        UpdateReviewScopeHint(); UpdateCounts();
    }
    private void ClearInspector()
    {
        _selectedId = null; _selectedRevision=null; DetailTitle.Text = "当前列表没有消息"; DetailMetadata.Text = "先到输入测试保存一条消息，或调整筛选条件。";
        DetailBody.Text = DetailSummary.Text = DetailRaw.Text = DetailAutomatic.Text = DetailEvidence.Text = CorrectionCategory.Text = CorrectionNumbers.Text = CorrectionAmount.Text = ReviewNote.Text = "";
        DetailItems.ItemsSource = null; HistoryText.Text = "尚无记录"; RememberCheck.IsChecked = false;DetailContext.Text="";DetailStatusBadge.Visibility=Visibility.Collapsed;
        EditSelectedButton.IsEnabled=DetailMoreButton.IsEnabled=ConfirmSelectionAction.IsEnabled=ReturnSelectionAction.IsEnabled=false;StructuredPane.Visibility=Visibility.Collapsed;CorrectionExpander.IsExpanded=ReviewDetailsExpander.IsExpanded=false;CorrectionExpander.Visibility=Visibility.Collapsed;ApplyAdaptiveLayout();
    }
    private void MessageSelected(object sender, SelectionChangedEventArgs e)
    {
        if (MessageList.SelectedItem is MessageRecord record) Run(() => DisplayDetail(record));
    }
    private void DisplayDetail(MessageRecord message)
    {
        _selectedId = message.Id;
        _selectedRevision = message.Revision;
        DetailTitle.Text = "消息详情"; DetailContext.Text=message.GroupName+" · "+message.ClockText;DetailMetadata.Text = message.Metadata + "\n" + message.SourceEvidence.Display;
        DetailRaw.Text = message.RawText;DetailBody.Text=message.RecognitionText;
        DetailStatusBadge.Visibility=Visibility.Visible;DetailStatusText.Text=NumberBoardPolicy.ExclusionReason(message) is null?"● 已计入统计":message.ExcludedFromReports?"未计入":"待处理";
        DetailClassification.Text=$"彩种　　{message.ClassificationMarket}\n玩法　　{message.ClassificationPlay}";
        DetailMarketValue.Text=message.ClassificationMarket;DetailPlayValue.Text=message.ClassificationPlay;DetailTotalAmount.Text=NumberBoardCsv.Money(message.Current.Items.Sum(x=>x.Amount))+"元";DetailSummary.Visibility=NumberBoardPolicy.ExclusionReason(message)is null?Visibility.Collapsed:Visibility.Visible;
        if(NumberBoardPolicy.ExclusionReason(message) is null)DetailSummary.Text=message.Current.Items.All(x=>x.Kind==TargetKind.Number)?$"合计 {NumberBoardCsv.Money(message.Current.Items.Sum(x=>x.Amount))}元":message.Current.Items.All(x=>x.Kind==TargetKind.TailGroup)?$"尾组合计 {NumberBoardCsv.Money(message.Current.Items.Sum(x=>x.Amount))}元":"号码与尾组分别计入";
        else DetailSummary.Text=message.ExcludedFromReports?"不参与金额累计":!message.IsRecognized?"未识别出明确的号码和金额":NumberBoardPolicy.ExclusionReason(message);
        StructuredPane.Visibility=message.Current.Items.Length>0?Visibility.Visible:Visibility.Collapsed;
        EditSelectedButton.IsEnabled=DetailMoreButton.IsEnabled=true;EditSelectedLabel.Text=message.IsRecognized?"修改结果":"补充识别结果";
        ConfirmSelectionAction.IsEnabled=message.IsRecognized&&!message.IsHumanReviewed&&!message.ExcludedFromReports;ReturnSelectionAction.IsEnabled=message.IsRecognized;
        CorrectionExpander.IsExpanded=ReviewDetailsExpander.IsExpanded=false;CorrectionExpander.Visibility=Visibility.Collapsed;
        ApplyAdaptiveLayout();
        DetailAutomatic.Text = $"原自动结果：{message.Automatic.Summary} / {MethodName(message.Automatic.Method)}\n原自动字段：{ItemSummary(message.Automatic)}\n当前结果：{message.Current.Summary} / {message.ReviewLabel}";
        DetailEvidence.Text = message.Current.Evidence + (message.Current.Warnings.Length > 0 ? "\n" + string.Join("\n", message.Current.Warnings) : "");
        DetailItems.ItemsSource = message.Current.Items;
        CorrectionCategory.Text = message.Current.Category ?? "号码与单项金额";
        CorrectionNumbers.Text = string.Join(" ", message.Current.Items.Select(i => i.Number));
        CorrectionAmount.Text = message.Current.Items.FirstOrDefault()?.Amount.ToString("0.##", CultureInfo.InvariantCulture) ?? "";
        CorrectionKind.SelectedIndex = message.Current.Items.FirstOrDefault()?.Kind == TargetKind.TailGroup ? 1 : 0;
        _editorKind = CorrectionKind.SelectedIndex;
        _editorCategory = CorrectionCategory.Text; _editorNumbers = CorrectionNumbers.Text; _editorAmount = CorrectionAmount.Text;
        ReviewNote.Text = message.ReviewNote ?? ""; RememberCheck.IsChecked = false;
        var history = Store.History(message.Id);
        HistoryText.Text = history.Count == 0 ? "尚无人工复核记录" : string.Join("\n\n", history.Select(h =>
            $"{h.At.ToLocalTime():MM-dd HH:mm:ss} · {h.Action}{(h.Remembered ? " · 当时保存为同文经验" : "")}\n{h.Before.Summary} → {h.After.Summary}\n原字段：{ItemSummary(h.Before)}\n新字段：{ItemSummary(h.After)}" + (string.IsNullOrEmpty(h.Note) ? "" : "\n备注：" + h.Note)));
    }
    private static string ItemSummary(Recognition decision) => decision.Items.Length == 0 ? "无号码金额字段" :
        string.Join("；", decision.Items.Take(8).Select(i => i.Display)) + (decision.Items.Length > 8 ? $"；…共 {decision.Items.Length} 项（完整字段见导出）" : "");
    private string SelectedId => _selectedId ?? throw new InvalidOperationException("请先选择一条消息。");
    private void ApplyReview(ReviewStatus status)
    {
        if (status == ReviewStatus.Confirmed && (CorrectionCategory.Text != _editorCategory || CorrectionNumbers.Text != _editorNumbers || CorrectionAmount.Text != _editorAmount || CorrectionKind.SelectedIndex != _editorKind))
            throw new InvalidOperationException("你修改了字段，请点击“保存人工纠正”，避免确认未保存的内容。");
        var message = Service.Review(SelectedId, status, CorrectionCategory.Text, CorrectionNumbers.Text,
            CorrectionAmount.Text, ReviewNote.Text, RememberCheck.IsChecked == true, CorrectionKind.SelectedIndex == 1 ? TargetKind.TailGroup : TargetKind.Number, expectedRevision:_selectedRevision);
        UpdateCounts(); NavigateTo(message);
        Show(status switch { ReviewStatus.Confirmed => "已标记为人工确认正确。", ReviewStatus.Corrected => "人工纠正已保存，原始文本和原自动结果仍保留。", _ => "已退回未归类，原文保留。" });
    }
    private void CorrectionCollapsed(Expander sender,ExpanderCollapsedEventArgs args){if(!CorrectionExpander.IsExpanded)CorrectionExpander.Visibility=Visibility.Collapsed;}
    private void EditSelectedClick(object sender,RoutedEventArgs e){if(_selectedId is null)return;CorrectionExpander.Visibility=Visibility.Visible;CorrectionExpander.IsExpanded=true;CorrectionNumbers.Focus(FocusState.Programmatic);}
    private void ConfirmClick(object sender, RoutedEventArgs e) => Run(() => ApplyReview(ReviewStatus.Confirmed));
    private void CorrectClick(object sender, RoutedEventArgs e) => Run(() => ApplyReview(ReviewStatus.Corrected));
    private void ReturnClick(object sender, RoutedEventArgs e) => Run(() => ApplyReview(ReviewStatus.Returned));
    private void UndoClick(object sender, RoutedEventArgs e) => Run(() => { var message = Service.UndoReview(SelectedId,_selectedRevision); UpdateCounts(); NavigateTo(message); Show("已撤销复核，移除该条消息保存的经验，并按当前规则重新识别。"); });
    private void ReclassifyClick(object sender, RoutedEventArgs e) => Run(() => { var message = Service.Reclassify(SelectedId,_selectedRevision); UpdateCounts(); NavigateTo(message); Show("已使用当前规则重新识别；结果仍待人工复核。"); });
    private void FilterClick(object sender, RoutedEventArgs e) => Run(() => RefreshMessages());
    private void RandomReviewClick(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (_shown.Count == 0) throw new InvalidOperationException("当前筛选没有可抽查消息。");
        var pool = _shown.Where(m => m.ReviewStatus == ReviewStatus.Unreviewed).ToArray();
        if (pool.Length == 0) pool = _shown.ToArray();
        var item = pool[Random.Shared.Next(pool.Length)]; MessageList.SelectedItem = item; MessageList.ScrollIntoView(item);
        Show("已从当前显示范围中随机选取一条，优先抽查未复核消息。");
    });
    private void RefreshRules() => RuleList.ItemsSource = Store.Rules();
    private void RuleSelected(object sender, SelectionChangedEventArgs e)
    {
        if (RuleList.SelectedItem is not KeywordRule rule) return;
        _ruleId = rule.Id; RuleName.Text = rule.Name; RuleCategory.Text = rule.Category;
        RuleTerms.Text = string.Join("\n", rule.Keywords); RuleGroup.Text = rule.GroupScope ?? ""; RuleEnabled.IsChecked = rule.Enabled;RuleAlert.IsChecked=rule.AlertEnabled;
    }
    private void NewRuleClick(object sender, RoutedEventArgs e)
    { _ruleId = null; RuleList.SelectedItem = null; RuleName.Text = RuleCategory.Text = RuleTerms.Text = RuleGroup.Text = ""; RuleEnabled.IsChecked = true;RuleAlert.IsChecked=false; }
    private void SaveRuleClick(object sender, RoutedEventArgs e) => Run(() =>
    {
        var terms = RuleTerms.Text.Split([',', '，', '\n', '\r', ';', '；'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToArray();
        var rule = new KeywordRule(_ruleId ?? Guid.NewGuid().ToString("N"), RuleName.Text.Trim(), RuleCategory.Text.Trim(), terms,
            string.IsNullOrWhiteSpace(RuleGroup.Text) ? null : RuleGroup.Text.Trim(), RuleEnabled.IsChecked == true){AlertEnabled=RuleAlert.IsChecked==true};
        Store.SaveRule(rule); _ruleId = rule.Id; RefreshRules(); Show("规则已保存。历史消息不会自动改写；可选择未复核消息重新识别。");
    });
    private async void DeleteRuleClick(object sender, RoutedEventArgs e)
    {
        if (_ruleId is null) { Show("请先选择一条规则。", true); return; }
        var id = _ruleId;
        try
        {
            var answer = await new ContentDialog { XamlRoot = Root.XamlRoot, Title = "删除这条分类规则？", Content = "已有消息和人工复核记录会保留。", PrimaryButtonText = "删除规则", CloseButtonText = "取消", DefaultButton = ContentDialogButton.Close }.ShowAsync();
            if (answer == ContentDialogResult.Primary) Run(() => { Store.DeleteRule(id); NewRuleClick(sender, e); RefreshRules(); Show("规则已删除。"); });
        }
        catch (Exception ex) { Show("无法打开确认窗口：0x" + ex.HResult.ToString("X8"), true); }
    }
    private FileSavePicker Picker(string name, string extension, string description)
    {
        var picker = new FileSavePicker { SuggestedFileName = name, SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeChoices.Add(description, new List<string> { extension });
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this)); return picker;
    }
    private async void ExportClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var file = await Picker("消息识别记录", ".json", "JSON 消息记录").PickSaveFileAsync();
            if (file is null) return;
            var messages = Store.Query(limit: -1);
            var export = new { Version = "0.10", ExportedAt = DateTimeOffset.Now, Messages = messages, ReviewHistory = messages.ToDictionary(m => m.Id, m => Store.History(m.Id)) };
            await FileIO.WriteTextAsync(file, JsonSerializer.Serialize(export, AssistantJson.Options));
            Show($"已导出 {messages.Count} 条记录及其复核历史。导出文件包含原文，请自行保管。");
        }
        catch (Exception ex) { Show("导出失败：0x" + ex.HResult.ToString("X8"), true); }
    }
    private async void BackupClick(object sender, RoutedEventArgs e)
    {
        try { var file = await Picker("消息识别数据库备份", ".db", "SQLite 数据库").PickSaveFileAsync(); if (file is not null) { Store.Backup(file.Path); Show("数据库备份完成，包含原文、规则与人工经验。"); } }
        catch (Exception ex) { Show("备份失败：0x" + ex.HResult.ToString("X8"), true); }
    }
    private async void ClearClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var answer = await new ContentDialog { XamlRoot = Root.XamlRoot, Title = "清空全部消息和人工经验？", Content = "这将删除所有消息、复核历史、同文经验和本地对账快照，保留关键词规则。无法撤销；需要保留时请先备份。", PrimaryButtonText = "确认清空", CloseButtonText = "取消", DefaultButton = ContentDialogButton.Close }.ShowAsync();
            if (answer != ContentDialogResult.Primary) return;
            Run(() => { Store.ClearMessages(); _lastSavedId = null; _selectedId = null; UpdateCounts(); ClearInspector(); if (IsMessagePage) RefreshMessages(); if (_page == "overview") _ = RefreshOverviewAsync(); Show("全部消息、复核历史、人工经验和对账快照已清空；关键词规则保留。"); });
        }
        catch (Exception ex) { Show("清空失败：0x" + ex.HResult.ToString("X8"), true); }
    }

    // Explicit CLI-only integration harness. Uses the same input/preview/save/review handlers as the UI.
    // Writes only to a new --smoke-dir; never opens the user's normal database.
    public object RunWorkflowSmoke()
    {
        SelectPage("input");
        void Check(bool valid, string why) { if (!valid) throw new InvalidOperationException("Workflow smoke: " + why); }
        _demoLoading = true; InputGroup.Text = "SYNTHETIC UI WORKFLOW"; InputText.Text = "01.02.03.各\n310";
        _demoLoading = false; _inputOrigin = MessageOrigin.Synthetic;
        _syntheticText = InputText.Text;
        PreviewClick(this, new RoutedEventArgs());
        Check(PreviewCategory.Text == "号码与单项金额 · 澳门", "preview category and default Macau");
        Check(((IEnumerable<NumberAmount>)PreviewItems.ItemsSource).All(i => i.Amount == 310m), "310 preserved");
        SubmitClick(this, new RoutedEventArgs());
        Check(Store.Stats().Recognized == 1 && Store.Stats().PendingReview == 1, "saved recognized");
        OpenLastClick(this, new RoutedEventArgs());
        Check(DetailRaw.Text == InputText.Text && DetailItems.ItemsSource is NumberAmount[] { Length: 3 }, "detail comparison");
        ConfirmClick(this, new RoutedEventArgs());
        Check(Store.Find(_lastSavedId!)!.ReviewStatus == ReviewStatus.Confirmed, "confirmed");
        CorrectionAmount.Text = "30"; RememberCheck.IsChecked = true;
        var beforeInvalidConfirm = Store.Find(_lastSavedId!)!.Revision;
        ConfirmClick(this, new RoutedEventArgs());
        Check(Store.Find(_lastSavedId!)!.Revision == beforeInvalidConfirm && Notice.Severity == InfoBarSeverity.Error, "edited fields cannot be silently confirmed");
        CorrectClick(this, new RoutedEventArgs());
        var corrected = Store.Find(_lastSavedId!)!;
        Check(corrected.Current.Items.All(i => i.Amount == 30m) && corrected.Automatic.Items.All(i => i.Amount == 310m), "correction preserves original automatic");
        Check(Store.Memories().Count == 1, "explicit experience");
        UndoClick(this, new RoutedEventArgs());
        Check(Store.Find(_lastSavedId!)!.Current.Items.All(i => i.Amount == 310m) && Store.Memories().Count == 0, "undo removes experience");
        ReturnClick(this, new RoutedEventArgs());
        Check(_page == "unknown" && Store.Stats().Unclassified == 1, "returned queue");
        _demoLoading = true; InputText.Text = "SYNTHETIC unsupported wording"; _demoLoading = false;
        _syntheticText = InputText.Text;
        SubmitClick(this, new RoutedEventArgs());
        Check(Store.Stats().Total == 2 && Store.Stats().Unclassified == 2, "unclassified preserved");
        SelectPage("input");
        _demoLoading = true; InputMode.SelectedIndex = 1;
        InputText.Text = "01/10\n02号买十米\nSYNTHETIC unknown batch";
        _syntheticText = InputText.Text; _demoLoading = false; _inputOrigin = MessageOrigin.Synthetic;
        PreviewClick(this, new RoutedEventArgs());
        Check(BatchResultList.ItemsSource is IReadOnlyList<BatchPreview> { Count: 3 }, "batch preview");
        SubmitClick(this, new RoutedEventArgs());
        Check(Store.Stats().Total == 5 && Store.Stats().Recognized == 2 && Store.Stats().Unclassified == 3, "batch save queues");
        _demoLoading = true; InputMode.SelectedIndex = 0; InputText.Text = "平特1-2尾各500";
        _syntheticText = InputText.Text; _demoLoading = false; _inputOrigin = MessageOrigin.Synthetic;
        SubmitClick(this, new RoutedEventArgs()); OpenLastClick(this, new RoutedEventArgs());
        Check(CorrectionKind.SelectedIndex == 1, "tail kind editor");
        CorrectionAmount.Text = "600"; CorrectClick(this, new RoutedEventArgs());
        Check(Store.Find(_lastSavedId!)!.Current.Items.All(i => i.Kind == TargetKind.TailGroup && i.Amount == 600), "tail review correction");
        UndoClick(this, new RoutedEventArgs());
        Check(Store.Find(_lastSavedId!)!.Current.Items.All(i => i.Kind == TargetKind.TailGroup && i.Amount == 500), "tail undo");
        return new { Success = true, SyntheticOnly = true, Preview = true, Save = true, RecognizedQueue = true,
            OriginalComparison = true, Confirm = true, UnsavedEditConfirmationPrevented = true, Correct = true, Undo = true, UnclassifiedQueue = true,
            BatchPreviewAndSave = true, TailGroupReviewAndUndo = true,
            AggregateAmountCalculated = false, WindowsNotificationAccess = false, Note = "In-process UI workflow; not screenshot or external interaction verification.", Database = Store.DatabasePath };
    }
}
