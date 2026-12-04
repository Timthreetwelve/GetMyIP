// Copyright (c) Tim Kennedy. All Rights Reserved. Licensed under the MIT License.

// System.Drawing should not be added to global usings
using System.Drawing;

namespace GetMyIP.Helpers;
internal static class TrayIconHelpers
{
    #region MainWindow Instance
    private static readonly MainWindow? _mainWindow = Application.Current.MainWindow as MainWindow;
    #endregion MainWindow Instance

    #region Properties
    private static string CurrentCountryCode { get; set; } = string.Empty;
    public static bool ShowProblemIcon { get; set; }
    #endregion Properties

    #region Set the tray icon
    /// <summary>
    /// Set the tray icon to the default "IP" icon or flag Icon.
    /// </summary>
    internal static void SetTrayIcon()
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            bool wasProblemIcon = CurrentCountryCode == "problem";
            if (ShowProblemIcon)
            {
                _mainWindow!.TbIcon.Icon = GetProblemIcon();
                CurrentCountryCode = "problem";
                CustomToolTip.Instance.ToolTipText = ToolTipHelper.BuildToolTip(true);
                return;
            }

            string? countryCode = GetCountryCode();
            if (UserSettings.Setting.ShowFlagIcon)
            {
                if (countryCode == CurrentCountryCode)
                {
                    return;
                }
                if (countryCode != null)
                {
                    _mainWindow!.TbIcon.Icon = GetCountryFlag(countryCode);
                    CurrentCountryCode = countryCode;
                }
                else
                {
                    _mainWindow!.TbIcon.Icon = GetDefaultIcon();
                    CurrentCountryCode = "default";
                }
            }
            else
            {
                _mainWindow!.TbIcon.Icon = GetDefaultIcon();
                CurrentCountryCode = "default";
            }

            if (wasProblemIcon)
            {
                CustomToolTip.Instance.ToolTipText = ToolTipHelper.BuildToolTip(true);
            }
        });
    }
    #endregion Set the tray icon

    #region Get the flag icon
    /// <summary>
    /// Gets the flag icon for the corresponding country code.
    /// </summary>
    /// <param name="country">Two-character country code.</param>
    /// <returns>Icon to be used by TaskBarIcon.Icon</returns>
    private static Icon GetCountryFlag(string country)
    {
        string iconFile = $"pack://application:,,,/Images/Flags/{country}.ico";
        try
        {
            _log.Debug($"Loading \"{country}\" flag icon");
            return new Icon(Application.GetResourceStream(new Uri(iconFile))!.Stream);
        }
        catch (Exception ex)
        {
            _log.Error(ex, $"Unable to load flag icon for \"{country}\"");
            return GetDefaultIcon();
        }
    }
    #endregion Get the flag icon

    #region Get the default "IP" icon
    /// <summary>
    /// Gets the default icon.
    /// </summary>
    /// <returns>The "IP" icon</returns>
    private static Icon GetDefaultIcon()
    {
        return new Icon(Application.GetResourceStream(new Uri("pack://application:,,,/images/ip.ico"))!.Stream);
    }
    #endregion Get the default "IP" icon

    #region Get the warning icon
    /// <summary>
    /// Gets the problem icon.
    /// </summary>
    /// <returns>The red icon</returns>
    private static Icon GetProblemIcon()
    {
        return new Icon(Application.GetResourceStream(new Uri("pack://application:,,,/images/warning.ico"))!.Stream);
    }
    #endregion Get the warning icon

    #region Get the current country code
    /// <summary>
    /// Gets the two-character country code.
    /// </summary>
    /// <returns>A two-character country code</returns>
    private static string? GetCountryCode()
    {
        return IPInfo.GeoInfoList.FirstOrDefault(x => x.Parameter == GetStringResource("External_CountryCode"))?.Value;
    }
    #endregion Get the current country code
}
