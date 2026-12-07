<p align="center">
  <a target="_blank" rel="noopener noreferrer">
    <img width="128" src="https://github.com/Timthreetwelve/GetMyIP/blob/main/Images/IP.png?raw=true" alt="Get My IP Logo">
  </a>
</p>
<h1 align="center">
  Get My IP
</h1>

<div align="center">
  
[![x64](https://img.shields.io/badge/platform-Windows_x64-darkblue?style=plastic)](https://www.microsoft.com/en-us/windows/)
[![NET10](https://img.shields.io/badge/.NET-10-blueviolet?style=plastic)](https://dotnet.microsoft.com/en-us/download) 
[![GitHub release (latest by date)](https://img.shields.io/github/v/release/Timthreetwelve/GetMyIP?style=plastic)](https://github.com/Timthreetwelve/GetMyIP/releases/latest)
[![GitHub Release Date](https://img.shields.io/github/release-date/timthreetwelve/getmyip?style=plastic&color=orange)](https://github.com/Timthreetwelve/GetMyIP/releases/latest)
[![GitHub commits since latest release (by date)](https://img.shields.io/github/commits-since/timthreetwelve/GetMyIP/latest?style=plastic)](https://github.com/Timthreetwelve/GetMyIP/commits/main)
[![GitHub last commit](https://img.shields.io/github/last-commit/timthreetwelve/GetMyIP?style=plastic)](https://github.com/Timthreetwelve/GetMyIP/commits/main)
[![GitHub Stars](https://img.shields.io/github/stars/timthreetwelve/GetMyIP?style=plastic&color=goldenrod&logo=github)](https://docs.github.com/en/get-started/exploring-projects-on-github/saving-repositories-with-stars)
[![GitHub all releases](https://img.shields.io/github/downloads/Timthreetwelve/GetMyIP/total?style=plastic&label=total%20downloads&color=teal)](https://github.com/Timthreetwelve/GetMyIP/releases)
[![GitHub release (by tag)](https://img.shields.io/github/downloads/timthreetwelve/GetMyIP/latest/total?style=plastic&color=2196F3&label=downloads%20latest%20version)](https://github.com/Timthreetwelve/GetMyIP/releases/latest)
[![GitHub Issues](https://img.shields.io/github/issues/timthreetwelve/GetMyIP?style=plastic&color=orangered)](https://github.com/Timthreetwelve/GetMyIP/issues)
[![GitHub Issues](https://img.shields.io/github/issues-closed/timthreetwelve/GetMyIP?style=plastic&color=slateblue)](https://github.com/Timthreetwelve/GetMyIP/issues)

</div>

### What is Get My IP?

Get My IP shows IP address and geolocation information that is freely available from a user-selectable list of providers. Be advised that Get My IP cannot change the IP or Geolocation information returned from the provider. 

#### Get My IP runs on .NET 10 on Windows (64-bit).
Self-contained versions are available if .NET 10 isn't installed. See the [releases page](https://github.com/Timthreetwelve/GetMyIP/releases).

### Features
* Shows internal and external IP addresses.
* Shows geolocation data for the external IP address.
* Choose from _multiple_ geolocation data providers.
* Shows all internal IP addresses if there are more than one.
* Optionally write _external_ IP information to a log file.
* Opens the default browser showing a map with the latitude and longitude found in the geolocation information.
* Choose between Google Maps, Bing Maps, Open Street Maps, or LatLong.net to display map.
* Optionally shows IPv6 addresses for internal addresses.
* Copy data to the clipboard in tab delimited format. Perfect for pasting into Excel.
* Copy indivdual values to the clipboard by right-clicking.
* Save data to a tab delimited text file.
* Select the accent color, font, font size, and any of five themes.
* Export and import application settings.
* Minimize to tray. 
* Customize the details shown in the tray icon [tooltip](https://github.com/Timthreetwelve/GetMyIP?tab=readme-ov-file#tray-icon).
* When the tray icon indicates a problem, its tooltip shows an error and the last successful update time, if available. The selected details return when the problem icon clears.
* Optional automatic refresh and notification when _external_ IP address changes. Be aware of _unexpected_ IP address changes.
* Automatic refresh stops if a provider's host cannot be found after the configured retries; re-enable it in settings when the connection is restored.
* You can choose to have the [tray icon be a flag](https://github.com/Timthreetwelve/GetMyIP/?tab=readme-ov-file#flag-as-tray-icon) that corresponds to the country of the IP address.
* Use the flag tray icon to quickly check VPN. If you use a VPN to hide your location (e.g., to view content from a specific country), it’s important to know whether your IP has actually changed to the desired server location.
* Quietly retry connection resets for up to 10 seconds before using the configured retry settings, which can help when switching VPNs.
* View/Save raw JSON returned from geolocation data providers.
* Delay initial request for IP/Geolocation data.
* Add the date and time of the last update/refresh to the tray icon tooltip.
* Display basic information about network adapters. 🆕

### Get My IP is multilingual!
New/updated translations are always welcome. Please see [Contribute a Translation](https://github.com/Timthreetwelve/GetMyIP/wiki/Contribute-a-Translation) topic in the Wiki if you would like to contribute a translation. 

### Download Get My IP

You can download the latest release from the [releases page](https://github.com/Timthreetwelve/GetMyIP/releases). Note that a "portable" releases are provided as well as the traditional installers.

### Screenshots

#### Internal
![Internal](Images/GetMyIP_Internal.png)

#### External
![External](Images/GetMyIP_External.png)

#### Tray Icon with Tooltip
![Tray Icon](https://github.com/Timthreetwelve/GetMyIP/blob/main/Images/Tray_Icon_with_Tooltip.png)

#### Flag as Tray Icon
![Tray Icon](Images/Tray_Icon_Flag.png)

*Some data has been obscured or faked for privacy*

### Contributors

<a href="https://github.com/timthreetwelve/getmyip/graphs/contributors">
  <img src="https://contrib.rocks/image?repo=timthreetwelve/getmyip" />
</a>

Made with [contrib.rocks](https://contrib.rocks).

### License
[MIT License](https://github.com/Timthreetwelve/GetMyIP/blob/main/LICENSE.txt)
