// Copyright (c) Tim Kennedy. All Rights Reserved. Licensed under the MIT License.

namespace GetMyIP.ViewModels;

internal sealed partial class NavigationViewModel : ObservableObject
{
    #region Constructor
    public NavigationViewModel()
    {
        Instance = this;

        if (CurrentViewModel is null)
        {
            Navigate(FindNavPage(UserSettings.Setting.InitialPage));
        }
    }
    #endregion Constructor

    #region MainWindow Instance
    private static readonly MainWindow? _mainWindow = Application.Current.MainWindow as MainWindow;
    #endregion MainWindow Instance

    #region Static instance of NavigationViewModel
    public static NavigationViewModel? Instance { get; private set; }
    #endregion Static instance of NavigationViewModel

    #region Properties
    [ObservableProperty]
    private object? _currentViewModel;

    [ObservableProperty]
    private string? _pageTitle;

    [ObservableProperty]
    private static NavigationItem? _navItem;

    [ObservableProperty]
    private bool _isExternalRequestInProgress;

    private readonly Dictionary<NavPage, object> _viewModelCache = [];
    #endregion Properties

    #region List of navigation items
    public static List<NavigationItem> NavigationViewModelTypes { get; set; } =
     [
            new ()
            {
                Name = GetStringResource("NavItem_Internal"),
                NavPage = NavPage.Internal,
                ViewModelType = typeof(InternalInfoViewModel),
                IconKind = PackIconKind.ComputerClassic,
                PageTitle =  GetStringResource("NavTitle_Internal")
            },
            new ()
            {
                Name = GetStringResource("NavItem_External"),
                NavPage = NavPage.External,
                ViewModelType = typeof(ExternalInfoViewModel),
                IconKind = PackIconKind.Web,
                PageTitle = GetStringResource("NavTitle_External")
            },
            new ()
            {
                Name = GetStringResource("NavItem_Adapters"),
                NavPage = NavPage.Adapters,
                ViewModelType = typeof(AdaptersViewModel),
                IconKind = PackIconKind.NetworkOutline,
                PageTitle = GetStringResource("NavTitle_Adapters")
            },
            new ()
            {
                Name = GetStringResource("NavItem_Settings"),
                NavPage=NavPage.Settings,
                ViewModelType= typeof(SettingsViewModel),
                IconKind=PackIconKind.SettingsOutline,
                PageTitle = GetStringResource("NavTitle_Settings")
            },
            new ()
            {
                Name = GetStringResource("NavItem_About"),
                NavPage=NavPage.About,
                ViewModelType= typeof(AboutViewModel),
                IconKind=PackIconKind.AboutCircleOutline,
                PageTitle = GetStringResource("NavTitle_About")
            },
            new ()
            {
                Name = GetStringResource("NavItem_Exit"),
                IconKind = PackIconKind.ExitToApp,
                IsExit = true
            }
        ];
    #endregion List of navigation items

    #region Navigation Methods
    internal static NavigationItem FindNavPage(NavPage page)
    {
        return NavigationViewModelTypes.Find(x => x.NavPage == page)!;
    }
    #endregion Navigation Methods

    #region Navigate Command
    [RelayCommand]
    private void Navigate(object param)
    {
        if (param is NavigationItem item)
        {
            if (item.IsExit)
            {
                App.ExplicitClose = true;
                Application.Current.Shutdown();
            }
            else if (item.ViewModelType is not null)
            {
                if (!_viewModelCache.TryGetValue(item.NavPage, out object? viewModel))
                {
                    viewModel = Activator.CreateInstance((Type)item.ViewModelType);
                    if (viewModel is not null)
                    {
                        _viewModelCache[item.NavPage] = viewModel;
                    }
                }

                CurrentViewModel = viewModel;
                PageTitle = item.PageTitle;
                NavItem = item;
                TempSettings.Setting.CurrentPage = item.NavPage.ToString();
            }
        }
    }
    #endregion Navigate Command

    #region Show Lat. Long. location in browser
    /// <summary>
    /// Opens the selected browser to the specified latitude and longitude
    /// </summary>
    [RelayCommand]
    private static void ShowMap()
    {
        IPInfo lat = IPInfo.GeoInfoList.FirstOrDefault(x => x.Parameter == GetStringResource("External_Latitude"))!;
        IPInfo lon = IPInfo.GeoInfoList.FirstOrDefault(x => x.Parameter == GetStringResource("External_Longitude"))!;
        if (lat.Value is not null && lon.Value is not null)
        {
            string url = UserSettings.Setting.MapProvider switch
            {
                (int)MapProvider.Bing => $"https://www.bing.com/maps/default.aspx?cp={lat.Value}~{lon.Value}&lvl=12",
                (int)MapProvider.LatLong => $"https://www.latlong.net/c/?lat={lat.Value}&long={lon.Value}",
                (int)MapProvider.OSM => $"https://www.openstreetmap.org/?mlat={lat.Value}&mlon={lon.Value}",
                _ => $"https://www.google.com/maps/@{lat.Value},{lon.Value},12z",
            };
            try
            {
                SnackBarMsg.ClearAndQueueMessage(GetStringResource("MsgText_BrowserOpening"));
                using Process p = new();
                p.StartInfo.FileName = url;
                p.StartInfo.UseShellExecute = true;
                p.StartInfo.ErrorDialog = false;
                _ = p.Start();
            }
            catch (Exception ex)
            {
                _log.Error(ex, GetStringResource("MsgText_BrowserUnableToOpen"));

                _ = MessageBox.Show(GetStringResource("MsgText_BrowserUnableToOpen"),
                                    "Get My IP ERROR",
                                    MessageBoxButton.OK,
                                    MessageBoxImage.Error);
            }
        }
        else
        {
            _ = new MDCustMsgBox(GetStringResource("MsgText_Error_LatLonUnavailable"),
                "Get My IP",
                ButtonType.Ok,
                false,
                true,
                _mainWindow,
                true).ShowDialog();
        }
    }
    #endregion Show Lat. Long. location in browser

    #region View log and readme
    [RelayCommand]
    public static void ViewLog()
    {
        TextFileViewer.ViewTextFile(GetLogfileName());
    }

    [RelayCommand]
    private static void ViewReadMe()
    {
        string dir = AppInfo.AppDirectory;
        TextFileViewer.ViewTextFile(Path.Combine(dir, "ReadMe.txt"));
    }
    #endregion View log and readme

    #region Copy to clipboard and file
    [RelayCommand]
    private static async Task CopyToClipboard()
    {
        StringBuilder sb = ListToStringBuilder();

        try
        {
            if (await ClipboardHelper.CopyTextToClipboardAsync(sb.ToString()))
            {
                _log.Debug($"IP information copied to clipboard. ({sb.Length} bytes)");
                SnackBarMsg.ClearAndQueueMessage(GetStringResource("MsgText_CopiedToClipboard"));
            }
            else
            {
                _log.Error("CopyToClipboard failed.");
                SnackBarMsg.ClearAndQueueMessage(GetStringResource("MsgText_CopyToClipboardFail"));
            }
        }
        catch (Exception ex)
        {
            _log.Error(ex, "CopyToClipboard failed.");
            SnackBarMsg.ClearAndQueueMessage(GetStringResource("MsgText_CopyToClipboardFail"));
        }
    }

    [RelayCommand]
    private static void CopyToFile()
    {
        try
        {
            SaveFileDialog dialog = new()
            {
                Filter = "Text File|*.txt",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                FileName = "IP_Info.txt"
            };
            var result = dialog.ShowDialog();
            if (result == true)
            {
                StringBuilder sb = ListToStringBuilder();
                File.WriteAllText(dialog.FileName, sb.ToString());
                _log.Debug($"IP information written to {PathHelpers.AnonymizePath(dialog.FileName)}. ({sb.Length} bytes)");
            }
        }
        catch (Exception ex)
        {
            _log.Error(ex, "CopyToFile failed.");
        }
    }

    private static StringBuilder ListToStringBuilder()
    {
        //Get ListView contents and separate parameter and value with a tab
        StringBuilder sb = new();
        foreach (IPInfo item in IPInfo.InternalList)
        {
            sb.Append(item.Parameter).Append('\t').AppendLine(item.Value);
        }
        foreach (IPInfo item in IPInfo.GeoInfoList)
        {
            sb.Append(item.Parameter).Append('\t').AppendLine(item.Value);
        }
        return sb;
    }
    #endregion Copy to clipboard and file

    #region Refresh button
    /// <summary>
    /// This method determines which data to refresh depending on which page is active when the refresh button is
    /// clicked.
    /// </summary>
    [RelayCommand]
    private static async Task RefreshFromButton()
    {
        if (TempSettings.Setting.CurrentPage == nameof(NavPage.Internal))
        {
            await IpHelpers.GetMyInternalIPAsync();
        }
        else if (TempSettings.Setting.CurrentPage == nameof(NavPage.External))
        {
            await RefreshExternalAsync();
        }
        else if (TempSettings.Setting.CurrentPage == nameof(NavPage.Adapters))
        {
            AdaptersViewModel.UpdateAdaptersList();
        }
        else
        {
            switch (UserSettings.Setting.InitialPage)
            {
                case NavPage.Internal:
                    await IpHelpers.GetMyInternalIPAsync();
                    _mainWindow!.NavigationListBox.SelectedValue = FindNavPage(UserSettings.Setting.InitialPage);
                    break;
                case NavPage.External:
                    await RefreshExternalAsync();
                    _mainWindow!.NavigationListBox.SelectedValue = FindNavPage(UserSettings.Setting.InitialPage);
                    break;
                case NavPage.Adapters:
                    AdaptersViewModel.UpdateAdaptersList();
                    _mainWindow!.NavigationListBox.SelectedValue = FindNavPage(UserSettings.Setting.InitialPage);
                    break;
                case NavPage.Settings:
                case NavPage.About:
                    _log.Debug("Refresh button clicked from Settings or About page.");
                    _log.Debug("Neither internal or external set as initial page. No action taken.");
                    break;
            }
        }
    }
    #endregion Refresh button

    #region Refresh (Used by refresh button and tray context menu)
    /// <summary>
    /// Refreshes internal and external IP info
    /// </summary>
    /// <returns>Task</returns>
    [RelayCommand]
    public static async Task RefreshIpInfo()
    {
        _log.Debug("Refreshing IP information");
        IpHelpers.ClearGeoInfoList();
        string returnedJson = await IpHelpers.GetAllInfoAsync();
        IpHelpers.ProcessProvider(returnedJson, false);
        CustomToolTip.Instance.ToolTipText = ToolTipHelper.BuildToolTip(true);
        TrayIconHelpers.SetTrayIcon();
        if (_mainWindow!.Visibility == Visibility.Visible)
        {
            SnackBarMsg.QueueMessageNoClear(GetStringResource("MsgText_Refreshed"), 1500);
        }
    }
    #endregion Refresh (Used by refresh button and tray context menu)

    #region Refresh external IP address info
    /// <summary>
    /// For use by the refresh option of the tray icon context menu and the periodic refresh option.
    /// </summary>
    /// <param name="cancellationToken">A token that cancels the external request.</param>
    /// <returns><see langword="true"/> if the provider returned information; otherwise, <see langword="false"/>.</returns>
    public static async Task<bool> RefreshExternalAsync(CancellationToken cancellationToken = default)
    {
        _log.Debug("Refreshing external IP information");
        string returnedJson = await IpHelpers.GetExternalAsync(cancellationToken);
        IpHelpers.ProcessProvider(returnedJson, true);
        CustomToolTip.Instance.ToolTipText = ToolTipHelper.BuildToolTip(true);
        TrayIconHelpers.SetTrayIcon();
        if (!string.IsNullOrEmpty(returnedJson) && _mainWindow!.Visibility == Visibility.Visible)
        {
            SnackBarMsg.QueueMessageNoClear(GetStringResource("MsgText_Refreshed"), 1500);
        }

        return !string.IsNullOrEmpty(returnedJson);
    }
    #endregion Refresh external IP address info

    #region Cancel external info retry/request
    [RelayCommand]
    private static void CancelExternalInfoRequest()
    {
        _ = IpHelpers.CancelExternalInfoRequest("User requested cancellation.");
    }
    #endregion Cancel external info retry/request

    #region Show Main Window
    [RelayCommand]
    private static void ShowMainWindow()
    {
        MainWindowHelpers.ShowMainWindow();
    }
    #endregion Show Main Window

    #region Exit (Shutdown)
    [RelayCommand]
    private static void Exit()
    {
        App.ExplicitClose = true;
        Application.Current.Shutdown();
    }
    #endregion Exit (Shutdown)

    #region Check for new release
    [RelayCommand]
    private static async Task CheckReleaseAsync()
    {
        await GitHubHelpers.CheckRelease();
    }
    #endregion Check for new release

    #region Save provider JSON to file
    [RelayCommand]
    private static void SaveProviderJson()
    {
        IpHelpers.SaveLatestJsonToFile();
    }
    #endregion Save provider JSON to file

    #region Stop refresh timers
    [RelayCommand]
    private static void StopRefresh()
    {
        RefreshHelpers.StopTimer();
        UserSettings.Setting.AutoRefresh = false;
    }
    #endregion Stop refresh timers

    #region Key down events
    /// <summary>
    /// Keyboard events
    /// </summary>
    [RelayCommand]
    private static async Task KeyDown(KeyEventArgs e)
    {

        // The case statements are in order by modifier keys (none, alt, control, control+shift), then key.
        // The underscore (_) is a discard for the value that is not needed.
        switch ((e.KeyboardDevice.Modifiers, e.Key, e.SystemKey))
        {
            case (ModifierKeys.None, Key.F1, _):
                _mainWindow!.NavigationListBox.SelectedValue = FindNavPage(NavPage.About);
                break;

            case (ModifierKeys.None, Key.F5, _):
                _ = RefreshIpInfo();
                break;

            case (ModifierKeys.None, Key.Escape, _):
                e.Handled = true;
                break;

            case (ModifierKeys.Alt, _, Key.F4):
                e.Handled = true; // Prevents the system beep
                App.ExplicitClose = true;
                Application.Current.Shutdown();
                break;

            case (ModifierKeys.Alt, _, Key.F12):
                e.Handled = true;
                SettingsViewModel.DumpSettings();
                _log.Debug($"Current window position - Top: {_mainWindow!.Top} Left: {_mainWindow.Left} Width: {_mainWindow.Width} Height: {_mainWindow.Height}");
                break;

            case (ModifierKeys.Alt, _, Key.F11):
                _log.Debug("Testing toast notification.");
                ToastHelpers.ShowToast(GetStringResource("MsgText_IpChangedToastLine1"),
                    $"{GetStringResource("MsgText_IpChangedToastLine2")} 123.456.789");
                break;

            case (ModifierKeys.Control, Key.OemComma, _):
                _mainWindow!.NavigationListBox.SelectedValue = FindNavPage(NavPage.Settings);
                break;

            case (ModifierKeys.Control, Key.C, _):
                await CopyToClipboard();
                break;

            case (ModifierKeys.Control, Key.J, _):
                IpHelpers.SaveLatestJsonToFile();
                break;

            case (ModifierKeys.Control, Key.Add or Key.OemPlus, _):
                MainWindowHelpers.EverythingLarger();
                ShowUIChangeMessage("size");
                break;

            case (ModifierKeys.Control, Key.Subtract or Key.OemMinus, _):
                MainWindowHelpers.EverythingSmaller();
                ShowUIChangeMessage("size");
                break;

            case (ModifierKeys.Control | ModifierKeys.Shift, Key.C, _):
                CycleColor();
                break;

            case (ModifierKeys.Control | ModifierKeys.Shift, Key.D, _):
                ConfigHelpers.DumpSettings();
                ViewLog();
                e.Handled = true;
                break;

            case (ModifierKeys.Control | ModifierKeys.Shift, Key.F, _):
                OpenAppFolder();
                break;

            case (ModifierKeys.Control | ModifierKeys.Shift, Key.K, _):
                CompareLanguageDictionaries();
                ViewLog();
                e.Handled = true;
                break;

            case (ModifierKeys.Control | ModifierKeys.Shift, Key.P, _):
                CycleProviders();
                break;

            case (ModifierKeys.Control | ModifierKeys.Shift, Key.R, _):
                CycleRowSpacing(e);
                break;

            case (ModifierKeys.Control | ModifierKeys.Shift, Key.S, _):
                TextFileViewer.ViewTextFile(ConfigHelpers.SettingsFileName!);
                break;

            case (ModifierKeys.Control | ModifierKeys.Shift, Key.T, _):
                CycleTheme();
                break;

            case (ModifierKeys.Control | ModifierKeys.Shift, Key.Add or Key.OemPlus, _):
                IncreaseFontSize();
                break;

            case (ModifierKeys.Control | ModifierKeys.Shift, Key.Subtract or Key.OemMinus, _):
                DecreaseFontSize();
                break;
        }
    }

    #region Helpers for key down events
    // The following methods are called by the KeyDown method above. They are separated out for clarity.
    // Hopefully the name of each method is self-explanatory.
    private static void OpenAppFolder()
    {
        try
        {
            using Process p = new();
            p.StartInfo.FileName = AppInfo.AppDirectory;
            p.StartInfo.UseShellExecute = true;
            p.StartInfo.ErrorDialog = false;
            _ = p.Start();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "OpenAppFolder failed.");
        }
    }

    private static void DecreaseFontSize()
    {
        if (UserSettings.Setting.SelectedFontSize > 8)
        {
            UserSettings.Setting.SelectedFontSize--;
        }
        ShowUIChangeMessage("fontSize");
    }

    private static void IncreaseFontSize()
    {
        if (UserSettings.Setting.SelectedFontSize < 24)
        {
            UserSettings.Setting.SelectedFontSize++;
        }
        ShowUIChangeMessage("fontSize");
    }

    private static void CycleProviders()
    {
        if (UserSettings.Setting.InfoProvider >= PublicInfoProvider.IP2Location)
        {
            UserSettings.Setting.InfoProvider = PublicInfoProvider.IpApiCom;
        }
        else
        {
            UserSettings.Setting.InfoProvider++;
        }
    }

    private static void CycleRowSpacing(KeyEventArgs e)
    {
        if (UserSettings.Setting.RowSpacing >= Spacing.Wide)
        {
            UserSettings.Setting.RowSpacing = Spacing.Compact;
        }
        else
        {
            UserSettings.Setting.RowSpacing++;
        }
        e.Handled = true;
    }

    private static void CycleColor()
    {
        if (UserSettings.Setting.PrimaryColor >= AccentColor.White)
        {
            UserSettings.Setting.PrimaryColor = AccentColor.Red;
        }
        else
        {
            UserSettings.Setting.PrimaryColor++;
        }
        ShowUIChangeMessage("color");
    }

    private static void CycleTheme()
    {
        UserSettings.Setting.UITheme = UserSettings.Setting.UITheme switch
        {
            ThemeType.Light => ThemeType.LightGray,
            ThemeType.LightGray => ThemeType.Dark,
            ThemeType.Dark => ThemeType.Darker,
            ThemeType.Darker => ThemeType.DarkBlue,
            ThemeType.DarkBlue => ThemeType.System,
            _ => ThemeType.Light,
        };
        ShowUIChangeMessage("theme");
    }
    #endregion Helpers for key down events

    #endregion Key down events

    #region Show snack bar message for UI changes
    private static void ShowUIChangeMessage(string messageType)
    {
        CompositeFormat? composite = null;
        string messageVar = string.Empty;

        switch (messageType)
        {
            case "size":
                composite = MsgTextUISizeSet;
                messageVar = EnumDescConverter.GetEnumDescription(UserSettings.Setting.UISize);
                break;
            case "theme":
                composite = MsgTextUIThemeSet;
                messageVar = EnumDescConverter.GetEnumDescription(UserSettings.Setting.UITheme);
                break;
            case "color":
                composite = MsgTextUIColorSet;
                messageVar = EnumDescConverter.GetEnumDescription(UserSettings.Setting.PrimaryColor);
                break;
            case "fontSize":
                composite = MsgTextFontSizeSet;
                messageVar = UserSettings.Setting.SelectedFontSize.ToString(CultureInfo.CurrentCulture);
                break;
        }

        if (composite is not null)
        {
            string message = string.Format(CultureInfo.InvariantCulture, composite, messageVar);
            SnackBarMsg.ClearAndQueueMessage(message, 2000);
        }
    }
    #endregion Show snack bar message for UI changes

    #region Copy DataGrid cell value
    /// <summary>
    /// Copy a DataGrid cell value to clipboard.
    /// </summary>
    [RelayCommand]
    public static async Task CopyCellValue(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            _log.Debug("Copy to clipboard called with no text to copy.");
            return;
        }

        try
        {
            if (await ClipboardHelper.CopyTextToClipboardAsync(text))
            {
                _log.Debug($"{text.Length} characters copied to the clipboard");
                SnackBarMsg.ClearAndQueueMessage(GetStringResource("MsgText_CopiedToClipboard"));
            }
            else
            {
                _log.Error("CopyCellValue clipboard copy failed.");
                SnackBarMsg.ClearAndQueueMessage(GetStringResource("MsgText_CopyToClipboardFail"));
            }
        }
        catch (Exception ex)
        {
            _log.Error(ex, $"CopyCellValue command failed. {ex.Message}");
            SnackBarMsg.ClearAndQueueMessage(GetStringResource("MsgText_CopyToClipboardFail"));
        }
    }
    #endregion Copy DataGrid cell value
}
