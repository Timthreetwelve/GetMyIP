// Copyright (c) Tim Kennedy. All Rights Reserved. Licensed under the MIT License.

namespace GetMyIP.Helpers;
/// <summary>
/// Class for finding IP address related information.
/// </summary>
internal static class IpHelpers
{
    #region NLog Permanent log
    private static readonly Logger _logPerm = LogManager.GetLogger("logPerm");
    #endregion NLog Permanent log

    #region Private fields
    /// <summary>
    /// HttpClient instance. Reused across requests.
    /// </summary>
    private static readonly HttpClient _httpClient = new();

    /// <summary>
    /// CancellationTokenSource for external IP requests, allowing cancellation of ongoing requests.
    /// </summary>
    private static CancellationTokenSource? _externalRequestCancellation;

    /// <summary>
    /// Lock object to synchronize access to the external request cancellation token source.
    /// </summary>
    private static readonly Lock _externalRequestLock = new();
    #endregion Private fields

    #region Properties
    /// <summary>
    /// Stores the most recently retrieved raw external JSON.
    /// </summary>
    private static string? LatestRawExternalJson { get; set; }

    /// <summary>
    /// Stores the date and time of the last successful external IP information retrieval.
    /// </summary>
    public static DateTime LastUpdated { get; private set; } = DateTime.MinValue;
    #endregion Properties

    #region Get only external info
    /// <summary>
    /// Get external (only) IP info <see langword="async"/>
    /// </summary>
    /// <returns>External IP info as string.</returns>
    public static async Task<string> GetExternalAsync(CancellationToken cancellationToken = default)
    {
        return await GetExternalInfo(cancellationToken);
    }
    #endregion Get only external info

    #region Get Internal & External info
    /// <summary>
    /// Get internal and external IP info <see langword="async"/>
    /// </summary>
    /// <returns>External IP info as string.</returns>
    public static async Task<string> GetAllInfoAsync(CancellationToken cancellationToken = default)
    {
        Task intInfo = GetMyInternalIPAsync();
        Task<string> extInfo = GetExternalInfo(cancellationToken);

        await Task.WhenAll(intInfo, extInfo);
        return await extInfo;
    }
    #endregion Get Internal & External info

    #region Get Internal IP
    /// <summary>
    /// Gets internal ip addresses asynchronously.
    /// </summary>
    public static async Task GetMyInternalIPAsync()
    {
        if (!ConnectivityHelpers.IsConnectedToNetwork())
        {
            _log.Error("A network connection was not found.");
            MessageHelpers.ShowErrorMessage(GetStringResource("MsgText_Error_NetworkNotFound"), MessageHelpers.ErrorSource.internalIP, true);
            return;
        }

        string ipv4Label = GetStringResource("Internal_IPv4Address");
        string ipv6Label = GetStringResource("Internal_IPv6Address");
        bool obfuscate = UserSettings.Setting.ObfuscateLog;
        bool includeV6 = UserSettings.Setting.IncludeV6;
        IPInfo.InternalList.Clear();

        _log.Debug("Starting discovery of internal IP information.");
        Stopwatch sw = Stopwatch.StartNew();
        string host = Dns.GetHostName();
        IPHostEntry hostEntry = await Dns.GetHostEntryAsync(host, CancellationToken.None);

        // Get info for each IPv4 host
        foreach (IPAddress address in hostEntry.AddressList)
        {
            if (address.AddressFamily == AddressFamily.InterNetwork)
            {
                IPInfo.InternalList.Add(new IPInfo(ipv4Label, address.ToString()));
                _log.Debug($"Internal IPv4 Address is {(obfuscate ? ObfuscateString(address.ToString()) : address)}");
            }
        }
        // and optionally for IPv6 host
        if (includeV6)
        {
            foreach (IPAddress address in hostEntry.AddressList)
            {
                if (address.AddressFamily == AddressFamily.InterNetworkV6)
                {
                    IPInfo.InternalList.Add(new IPInfo(ipv6Label, address.ToString()));
                    _log.Debug($"Internal IPv6 Address is {(obfuscate ? ObfuscateString(address.ToString()) : address)}");
                }
            }
        }
        sw.Stop();
        _log.Debug($"Internal address discovery took {sw.Elapsed.TotalMilliseconds:N2} ms");
    }
    #endregion Get Internal IP

    #region Get External IP & Geolocation info
    /// <summary>
    /// Retrieves external IP and geolocation information using the configured public information provider.
    /// </summary>
    /// <returns>
    /// A task representing the asynchronous operation. The task result contains a JSON string with the external IP information.
    /// </returns>
    public static async Task<string> GetExternalInfo(CancellationToken cancellationToken = default)
    {
        Stopwatch sw = Stopwatch.StartNew();
        string url;
        bool canMap;

        switch (UserSettings.Setting.InfoProvider)
        {
            case PublicInfoProvider.SeeIP:
                url = AppConstString.SeeIpURL;
                canMap = true;
                break;
            case PublicInfoProvider.FreeIpApi:
                url = AppConstString.FreeIpApiUrl;
                canMap = true;
                break;
            case PublicInfoProvider.IP2Location:
                url = AppConstString.IP2LocationURL;
                canMap = true;
                break;
            default:
                url = AppConstString.IpApiUrl;
                canMap = true;
                break;
        }

        CancellationTokenSource linkedCts = BeginExternalInfoRequest(cancellationToken);

        try
        {
            string someJson = await GetIPInfoAsync(url, linkedCts.Token);
            Map.Instance.CanMap = canMap;
            sw.Stop();
            _log.Debug($"External IP information discovery took {sw.Elapsed.TotalMilliseconds:N2} ms");
            return someJson;
        }
        // No catch block here because exceptions are handled in GetIPInfoAsync. The finally block ensures cleanup.
        finally
        {
            EndExternalInfoRequest(linkedCts);
        }
    }

    /// <summary>
    /// Retrieves IP information from the specified URL.
    /// </summary>
    /// <param name="url">The URL to retrieve IP information from.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>IP information as a string.</returns>
    private static async Task<string> GetIPInfoAsync(string url, CancellationToken cancellationToken = default)
    {
        (int maxRetries, int delaySeconds) = GetRetrySettings();
        int requestRetryCount = 0;
        int ipv6RetryCount = 0;
        ConnectionResetRetryState connectionResetRetry = new();

        Uri uri = new(url);
        string baseUri = uri.GetLeftPart(UriPartial.Authority);
        _log.Debug("Starting discovery of external IP information.");

        while (requestRetryCount <= maxRetries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _log.Debug($"Connecting to: {baseUri}");

            try
            {
                using HttpResponseMessage response = await GetWithConnectionResetRetryAsync(_httpClient, uri, connectionResetRetry, cancellationToken);

                if (response.StatusCode == HttpStatusCode.OK)
                {
                    (bool shouldRetryIpv6, int nextIpv6RetryCount, string result) =
                        await HandleOkResponseAsync(url, baseUri, response, ipv6RetryCount, cancellationToken);

                    ipv6RetryCount = nextIpv6RetryCount;

                    if (shouldRetryIpv6)
                    {
                        continue;
                    }

                    return result;
                }

                (bool shouldRetry, int nextRequestRetryCount) = await TryHandleTransientResponseAsync(
                    response,
                    requestRetryCount,
                    maxRetries,
                    delaySeconds,
                    url,
                    cancellationToken);

                requestRetryCount = nextRequestRetryCount;

                if (shouldRetry)
                {
                    continue;
                }

                return await HandleNonSuccessResponseAsync(response, baseUri, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                _log.Info("External IP request was canceled.");
                return string.Empty;
            }
            catch (Exception ex) when (ex is HttpRequestException || IsSocketError(ex, SocketError.HostNotFound))
            {
                (bool shouldRetry, int nextRequestRetryCount) = await TryHandleRequestExceptionAsync(
                    ex,
                    requestRetryCount,
                    maxRetries,
                    delaySeconds,
                    url,
                    cancellationToken);

                requestRetryCount = nextRequestRetryCount;

                if (shouldRetry)
                {
                    continue;
                }

                return string.Empty;
            }
            catch (Exception ex)
            {
                _log.Error(ex, $"Error retrieving data: {ex.Message}");
                TrayIconHelpers.ShowProblemIcon = true;
                _log.Error($"Max retry count ({maxRetries}) reached.");
                string msg = string.Format(CultureInfo.InvariantCulture, MsgTextErrorConnecting, ex.Message);
                MessageHelpers.ShowErrorMessage(msg, MessageHelpers.ErrorSource.externalIP, true);
                MessageHelpers.ShowErrorMessage(GetStringResource("MsgText_Error_SeeLog"), MessageHelpers.ErrorSource.externalIP, false);
                MessageHelpers.ShowErrorMessage(string.Format(CultureInfo.InvariantCulture, MsgTextMaxRetriesReached, maxRetries), MessageHelpers.ErrorSource.externalIP, false);
                return string.Empty;
            }
        }

        _log.Error($"Max retry count ({maxRetries}) reached.");
        MessageHelpers.ShowErrorMessage(string.Format(CultureInfo.InvariantCulture, MsgTextMaxRetriesReached, maxRetries), MessageHelpers.ErrorSource.externalIP, false);
        return string.Empty;
    }

    private sealed class ConnectionResetRetryState
    {
        public bool Used { get; set; }
    }

    /// <summary>
    /// Sends an HTTP request, quietly retrying connection resets for up to ten seconds before returning control to the normal retry process.
    /// </summary>
    /// <param name="client">The HTTP client used to send the request.</param>
    /// <param name="uri">The URI to request.</param>
    /// <param name="retryState">Tracks whether the quiet retry window has already been used for this operation.</param>
    /// <param name="cancellationToken">A token that cancels the request or retry delay.</param>
    /// <returns>The HTTP response, which the caller must dispose.</returns>
    /// <exception cref="HttpRequestException">A connection reset persists or the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">The operation is canceled.</exception>
    private static async Task<HttpResponseMessage> GetWithConnectionResetRetryAsync(
        HttpClient client,
        Uri uri,
        ConnectionResetRetryState retryState,
        CancellationToken cancellationToken)
    {
        try
        {
            return await client.GetAsync(uri, cancellationToken);
        }
        catch (Exception ex) when (IsConnectionReset(ex))
        {
            if (retryState.Used)
            {
                ThrowConnectionReset(ex);
            }

            retryState.Used = true;
            Exception lastReset = ex;
            Stopwatch elapsed = Stopwatch.StartNew();
            // Retry is fixed for up to 10 seconds with 1-second intervals. This is a quiet retry and does not count against the normal retry process.
            // The duration may be adjusted in the future depending on real-world behavior and user feedback.
            TimeSpan retryWindow = TimeSpan.FromSeconds(10);
            TimeSpan retryInterval = TimeSpan.FromSeconds(1);

            _log.Warn($"Connection reset detected. Retrying quietly for up to {retryWindow.TotalSeconds} seconds.");
            while (elapsed.Elapsed < retryWindow)
            {
                TimeSpan remaining = retryWindow - elapsed.Elapsed;
                if (remaining <= TimeSpan.Zero)
                {
                    break;
                }

                await Task.Delay(remaining < retryInterval ? remaining : retryInterval, cancellationToken);
                remaining = retryWindow - elapsed.Elapsed;
                if (remaining <= TimeSpan.Zero)
                {
                    break;
                }

                using CancellationTokenSource attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                attemptCts.CancelAfter(remaining);
                try
                {
                    return await client.GetAsync(uri, attemptCts.Token);
                }
                catch (OperationCanceledException) when (attemptCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception retryException) when (IsConnectionReset(retryException))
                {
                    lastReset = retryException;
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            ThrowConnectionReset(lastReset);
            throw new InvalidOperationException("Connection reset handling unexpectedly returned.");
        }
    }

    /// <summary>
    /// Checks an exception and its inner exceptions for a connection-reset socket error.
    /// </summary>
    /// <param name="exception">The exception to inspect.</param>
    /// <returns><see langword="true"/> if a connection reset was found; otherwise, <see langword="false"/>.</returns>
    private static bool IsConnectionReset(Exception exception)
    {
        return IsSocketError(exception, SocketError.ConnectionReset);
    }

    /// <summary>
    /// Checks an exception and its inner exceptions for the specified socket error.
    /// </summary>
    /// <param name="exception">The exception to inspect.</param>
    /// <param name="socketError">The socket error to find.</param>
    /// <returns><see langword="true"/> if the socket error was found; otherwise, <see langword="false"/>.</returns>
    private static bool IsSocketError(Exception exception, SocketError socketError)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is SocketException socketException && socketException.SocketErrorCode == socketError)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Propagates a connection reset as an HTTP request exception for the normal retry process.
    /// </summary>
    /// <param name="exception">The connection-reset exception to propagate.</param>
    /// <exception cref="HttpRequestException">Always thrown; existing HTTP request exceptions retain their original stack trace.</exception>
    [DoesNotReturn]
    private static void ThrowConnectionReset(Exception exception)
    {
        if (exception is HttpRequestException)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception).Throw();
        }

        throw new HttpRequestException(exception.Message, exception);
    }

    /// <summary>
    /// Gets and clamps retry-related settings for external provider calls.
    /// </summary>
    /// <returns>A tuple containing the maximum retry count and retry delay in seconds.</returns>
    private static (int MaxRetries, int DelaySeconds) GetRetrySettings()
    {
        int maxRetries = Math.Clamp(UserSettings.Setting.RetryMax, 1, 100);
        int delaySeconds = Math.Clamp(UserSettings.Setting.RetrySeconds, 10, 3600);
        return (maxRetries, delaySeconds);
    }

    /// <summary>
    /// Handles a successful (<see cref="HttpStatusCode.OK"/>) provider response:
    /// reads JSON, validates payload, applies IPv6 retry policy, and sets success UI state.
    /// </summary>
    /// <param name="url">The original provider URL (used for validation/log context).</param>
    /// <param name="baseUri">The provider authority (used for logging).</param>
    /// <param name="response">The successful HTTP response.</param>
    /// <param name="ipv6RetryCount">Current IPv6 retry count.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>
    /// A tuple containing:
    /// <list type="bullet">
    /// <item><description>Whether IPv6 retry should continue loop execution.</description></item>
    /// <item><description>Updated IPv6 retry count.</description></item>
    /// <item><description>JSON result for the caller (or <see cref="string.Empty"/> on failure).</description></item>
    /// </list>
    /// </returns>
    private static async Task<(bool ShouldRetryIpv6, int NextIpv6RetryCount, string Result)> HandleOkResponseAsync(
        string url,
        string baseUri,
        HttpResponseMessage response,
        int ipv6RetryCount,
        CancellationToken cancellationToken)
    {
        LatestRawExternalJson = await response.Content.ReadAsStringAsync(cancellationToken);
        _log.Debug($"Received status code: {(int)response.StatusCode} - {response.ReasonPhrase} from {baseUri}");

        if (!CheckJson(url, LatestRawExternalJson))
        {
            TrayIconHelpers.ShowProblemIcon = true;
            ShowLastRefresh();
            return (false, ipv6RetryCount, string.Empty);
        }

        if (UserSettings.Setting.RetryIfIpv6)
        {
            string ipAddress = ExtractIpFromJson(LatestRawExternalJson);

            if (!string.IsNullOrEmpty(ipAddress) && IsIpv6Address(ipAddress))
            {
                (bool shouldRetry, int nextIpv6RetryCount) = await TryHandleIpv6RetryAsync(ipAddress, ipv6RetryCount, cancellationToken);

                if (shouldRetry)
                {
                    return (true, nextIpv6RetryCount, string.Empty);
                }

                return (false, nextIpv6RetryCount, string.Empty);
            }

            ipv6RetryCount = 0;
        }

        TrayIconHelpers.ShowProblemIcon = false;
        TrayIconHelpers.SetTrayIcon();
        LastUpdated = DateTime.UtcNow;
        return (false, ipv6RetryCount, LatestRawExternalJson);
    }

    /// <summary>
    /// Handles transient HTTP status codes by incrementing retry state, logging, and waiting before retry.
    /// </summary>
    /// <param name="response">The HTTP response to evaluate.</param>
    /// <param name="requestRetryCount">Current request retry count.</param>
    /// <param name="maxRetries">Maximum allowed request retries.</param>
    /// <param name="delaySeconds">Fallback retry delay in seconds.</param>
    /// <param name="url">The provider URL for retry notifications.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the delay.</param>
    /// <returns>
    /// A tuple containing:
    /// <list type="bullet">
    /// <item><description>Whether caller should retry.</description></item>
    /// <item><description>Updated request retry count.</description></item>
    /// </list>
    /// </returns>
    private static async Task<(bool ShouldRetry, int NextRetryCount)> TryHandleTransientResponseAsync(
        HttpResponseMessage response,
        int requestRetryCount,
        int maxRetries,
        int delaySeconds,
        string url,
        CancellationToken cancellationToken)
    {
        if (!IsTransientStatusCode(response.StatusCode) || requestRetryCount >= maxRetries)
        {
            return (false, requestRetryCount);
        }

        int nextRetryCount = requestRetryCount + 1;
        int retryDelaySeconds = GetRetryDelaySeconds(response, delaySeconds);

        _log.Warn($"Transient status code {(int)response.StatusCode} - {response.ReasonPhrase}. Retry {nextRetryCount}/{maxRetries} in {retryDelaySeconds}s.");
        await DelayAndNotifyRetryAsync(retryDelaySeconds, nextRetryCount, maxRetries, url, cancellationToken);

        return (true, nextRetryCount);
    }

    /// <summary>
    /// Handles non-success HTTP responses that are not retried, including logging and user notifications.
    /// </summary>
    /// <param name="response">The HTTP response.</param>
    /// <param name="baseUri">The provider authority used in log messages.</param>
    /// <param name="cancellationToken">A cancellation token for reading response content.</param>
    /// <returns><see cref="string.Empty"/>.</returns>
    private static async Task<string> HandleNonSuccessResponseAsync(
        HttpResponseMessage response,
        string baseUri,
        CancellationToken cancellationToken)
    {
        _log.Error($"Received status code: {(int)response.StatusCode} - {response.ReasonPhrase} from {baseUri}");

        string responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!string.IsNullOrWhiteSpace(responseBody))
        {
            string trimmed = responseBody.Length > 512 ? $"{responseBody[..512]}..." : responseBody;
            _log.Warn($"Response body: {trimmed}");
        }

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            MessageHelpers.ShowErrorMessage(GetStringResource("MsgText_Error_TooManyRequests"), MessageHelpers.ErrorSource.externalIP, true);
        }
        else
        {
            string status = $"{(int)response.StatusCode} - {response.ReasonPhrase}";
            string msg = string.Format(CultureInfo.InvariantCulture, MsgTextErrorConnecting, $" ({status})");
            MessageHelpers.ShowErrorMessage(msg, MessageHelpers.ErrorSource.externalIP, false);
        }

        MessageHelpers.ShowErrorMessage(GetStringResource("MsgText_Error_SeeLog"), MessageHelpers.ErrorSource.externalIP, false);
        ShowLastRefresh();
        TrayIconHelpers.ShowProblemIcon = true;
        return string.Empty;
    }

    /// <summary>
    /// Handles HTTP request and host-not-found errors, including retry delay and terminal failure messaging.
    /// </summary>
    /// <param name="exception">The exception raised by the request.</param>
    /// <param name="requestRetryCount">Current request retry count.</param>
    /// <param name="maxRetries">Maximum allowed request retries.</param>
    /// <param name="delaySeconds">Retry delay in seconds.</param>
    /// <param name="url">The provider URL used for logging.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the retry delay.</param>
    /// <returns>
    /// A tuple containing:
    /// <list type="bullet">
    /// <item><description>Whether caller should retry.</description></item>
    /// <item><description>Updated request retry count.</description></item>
    /// </list>
    /// </returns>
    private static async Task<(bool ShouldRetry, int NextRetryCount)> TryHandleRequestExceptionAsync(
        Exception exception,
        int requestRetryCount,
        int maxRetries,
        int delaySeconds,
        string url,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _log.Error(exception, exception.Message);
        TrayIconHelpers.ShowProblemIcon = true;
        TrayIconHelpers.SetTrayIcon();

        if (requestRetryCount < maxRetries)
        {
            int nextRetryCount = requestRetryCount + 1;
            string msg = string.Format(CultureInfo.InvariantCulture, MsgTextErrorConnecting, exception.Message);
            MessageHelpers.ShowErrorMessage(msg, MessageHelpers.ErrorSource.externalIP, false);

            if (exception is HttpRequestException { StatusCode: not null } httpException)
            {
                _log.Warn($"Received status code {httpException.StatusCode} from {url}");
            }

            await DelayAndNotifyRetryAsync(delaySeconds, nextRetryCount, maxRetries, url, cancellationToken);
            return (true, nextRetryCount);
        }

        string finalMsg = string.Format(CultureInfo.InvariantCulture, MsgTextErrorConnecting, exception.Message);
        _log.Error(finalMsg);
        _log.Error($"Max retry count ({maxRetries}) reached.");
        MessageHelpers.ShowErrorMessage(finalMsg, MessageHelpers.ErrorSource.externalIP, false);
        MessageHelpers.ShowErrorMessage(GetStringResource("MsgText_Error_SeeLog"), MessageHelpers.ErrorSource.externalIP, false);
        MessageHelpers.ShowErrorMessage(string.Format(CultureInfo.InvariantCulture, MsgTextMaxRetriesReached, maxRetries), MessageHelpers.ErrorSource.externalIP, false);

        if (IsSocketError(exception, SocketError.HostNotFound))
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                bool wasAutoRefreshEnabled = UserSettings.Setting.AutoRefresh;
                RefreshHelpers.StopTimer();
                UserSettings.Setting.AutoRefresh = false;
                if (wasAutoRefreshEnabled)
                {
                    MessageHelpers.ShowErrorMessage(GetStringResource("MsgText_PeriodicRefreshStopped"), MessageHelpers.ErrorSource.externalIP, false);
                }
            });
        }

        return (false, requestRetryCount);
    }

    /// <summary>
    /// Applies the IPv6 retry policy when an IPv6 external address is returned and IPv6 retry is enabled.
    /// </summary>
    /// <param name="ipAddress">The returned IP address identified as IPv6.</param>
    /// <param name="ipv6RetryCount">Current IPv6 retry count.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the retry delay.</param>
    /// <returns>
    /// A tuple containing:
    /// <list type="bullet">
    /// <item><description>Whether caller should retry.</description></item>
    /// <item><description>Updated IPv6 retry count.</description></item>
    /// </list>
    /// </returns>
    private static async Task<(bool ShouldRetry, int NextIpv6RetryCount)> TryHandleIpv6RetryAsync(
        string ipAddress,
        int ipv6RetryCount,
        CancellationToken cancellationToken)
    {
        TrayIconHelpers.ShowProblemIcon = true;
        TrayIconHelpers.SetTrayIcon();

        int ipv6MaxRetries = Math.Clamp(UserSettings.Setting.RetryIfIpv6Max, 1, 100);
        int ipv6Delay = Math.Clamp(UserSettings.Setting.RetryIfIpv6Seconds, 2, 60);

        if (ipv6RetryCount >= ipv6MaxRetries)
        {
            _log.Error($"Max IPv6 retry count ({ipv6RetryCount} of {ipv6MaxRetries}) reached.");
            string maxMsgPart1 = string.Format(CultureInfo.InvariantCulture, MsgTextErrorIPv6RetryMaxLine1, ipv6MaxRetries);
            string maxMsgPart2 = GetStringResource("MsgText_Error_IPv6RetryMaxLine2");
            MessageHelpers.ShowErrorMessage($"{maxMsgPart1}\n{maxMsgPart2}", MessageHelpers.ErrorSource.externalIP, false);
            return (false, ipv6RetryCount);
        }

        int nextRetryCount = ipv6RetryCount + 1;
        _log.Warn($"IPv6 address ({ipAddress}) received while IPv6 retry option enabled. Retrying in {ipv6Delay} seconds ({nextRetryCount}/{ipv6MaxRetries})");

        string msgPart1 = string.Format(CultureInfo.InvariantCulture, MsgTextErrorIPv6Received, ipAddress);
        string msgPart2 = string.Format(CultureInfo.InvariantCulture, MsgTextRetryAttempt, ipv6Delay, nextRetryCount, ipv6MaxRetries);
        MessageHelpers.ShowErrorMessage($"{msgPart1}\n{msgPart2}", MessageHelpers.ErrorSource.externalIP, nextRetryCount == 1);

        if (NavigationViewModel.Instance is { } vm)
        {
            vm.IsExternalRequestInProgress = true;
        }

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(ipv6Delay), cancellationToken);
        }
        finally
        {
            if (NavigationViewModel.Instance is { } vm2)
            {
                vm2.IsExternalRequestInProgress = false;
            }
        }

        return (true, nextRetryCount);
    }
    #endregion Get External IP & Geolocation info

    #region Delay and Notify Retry
    /// <summary>
    /// Delays for a specified number of seconds and notifies about a retry attempt.
    /// </summary>
    /// <param name="delaySeconds">The delay in seconds before retrying.</param>
    /// <param name="retryAttempt">The current retry attempt number.</param>
    /// <param name="maxRetries">The maximum number of retry attempts.</param>
    /// <param name="provider">The provider URL.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    private static async Task DelayAndNotifyRetryAsync(int delaySeconds, int retryAttempt, int maxRetries, string provider, CancellationToken cancellationToken)
    {
        _log.Warn($"Retrying in {delaySeconds} seconds {retryAttempt}/{maxRetries}");
        string msg = string.Format(CultureInfo.InvariantCulture, MsgTextRetryAttempt, delaySeconds, retryAttempt, maxRetries);
        Uri uri = new(provider);
        provider = uri.GetLeftPart(UriPartial.Authority);
        string now = DateTime.Now.ToLongTimeString();
        msg = $"{now} – {provider} – {msg}";
        MessageHelpers.ShowErrorMessage(msg, MessageHelpers.ErrorSource.externalIP, retryAttempt == 1);

        if (NavigationViewModel.Instance is { } vm)
        {
            vm.IsExternalRequestInProgress = true;
        }

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(delaySeconds), cancellationToken);
        }
        finally
        {
            if (NavigationViewModel.Instance is { } vm2)
            {
                vm2.IsExternalRequestInProgress = false;
            }
        }
    }
    #endregion Delay and Notify Retry

    #region Transient Status Code
    /// <summary>
    /// Determines whether the specified HTTP status code is considered transient.
    /// </summary>
    /// <param name="statusCode">The HTTP status code to evaluate.</param>
    /// <returns><see langword="true"/> if the status code is transient; otherwise, <see langword="false"/>.</returns>
    private static bool IsTransientStatusCode(HttpStatusCode statusCode)
    {
        return statusCode == HttpStatusCode.RequestTimeout || (int)statusCode >= 500;
    }
    #endregion Transient Status Code

    #region Get Retry Delay Seconds
    /// <summary>
    /// Gets the retry delay in seconds from the HTTP response or uses the fallback value.
    /// </summary>
    /// <param name="response">The HTTP response message.</param>
    /// <param name="fallbackDelaySeconds">The fallback delay in seconds if the response does not specify a retry delay.</param>
    /// <returns>The retry delay in seconds.</returns>
    private static int GetRetryDelaySeconds(HttpResponseMessage response, int fallbackDelaySeconds)
    {
        if (response.Headers.RetryAfter?.Delta is TimeSpan delta && delta > TimeSpan.Zero)
        {
            return Math.Clamp((int)Math.Ceiling(delta.TotalSeconds), 1, 3600);
        }

        if (response.Headers.RetryAfter?.Date is DateTimeOffset retryDate)
        {
            double seconds = (retryDate - DateTimeOffset.UtcNow).TotalSeconds;
            if (seconds > 0)
            {
                return Math.Clamp((int)Math.Ceiling(seconds), 1, 3600);
            }
        }

        return fallbackDelaySeconds;
    }
    #endregion Get Retry Delay Seconds

    #region Process Json based on which provider was used
    /// <summary>
    /// Process Json based on which provider was used
    /// </summary>
    /// <param name="returnedJson">Json file to process</param>
    /// <param name="quiet">If <see langword="true"/>, limit what is written to the log</param>
    public static void ProcessProvider(string returnedJson, bool quiet)
    {
        try
        {
            if (!string.IsNullOrEmpty(returnedJson))
            {
                ClearGeoInfoList();
                switch (UserSettings.Setting.InfoProvider)
                {
                    case PublicInfoProvider.IpApiCom:
                        ProcessJson<IpApiCom>(returnedJson, quiet, "SettingsEnum_Provider_IpApiCom");
                        break;
                    case PublicInfoProvider.SeeIP:
                        ProcessJson<SeeIP>(returnedJson, quiet, "SettingsEnum_Provider_SeeIp");
                        break;
                    case PublicInfoProvider.FreeIpApi:
                        ProcessJson<FreeIpApi>(returnedJson, quiet, "SettingsEnum_Provider_FreeIpApi");
                        break;
                    case PublicInfoProvider.IP2Location:
                        ProcessJson<IP2Location>(returnedJson, quiet, "SettingsEnum_Provider_Ip2Location");
                        break;
                    default:
                        _log.Error("Invalid External IP information provider. Check the provider in Settings > Application Settings.");
                        MessageHelpers.ShowErrorMessage(GetStringResource("MsgText_InvalidProvider"),
                                       MessageHelpers.ErrorSource.externalIP,
                                       true);
                        break;
                }
                ShowLastRefresh();
            }
            else
            {
                _log.Error("There was a problem either connecting to the information provider or with processing the returned data.");
            }
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Error adding to GeoInfoList");
            if (ex.StackTrace is not null)
            {
                _log.Error(ex.StackTrace);
            }
        }
    }

    /// <summary>
    /// Generic method to process JSON based on the provider type.
    /// </summary>
    /// <typeparam name="T">The type of the provider.</typeparam>
    /// <param name="json">The JSON string to process.</param>
    /// <param name="quiet">If <see langword="true"/>, limit what is written to the log.</param>
    /// <param name="providerResourceKey">The resource key for the provider name.</param>
    private static void ProcessJson<T>(string json, bool quiet, string providerResourceKey) where T : class
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            try
            {
                T? info = JsonSerializer.Deserialize<T>(json, JsonHelpers.JsonOptions);
                if (info == null)
                {
                    _log.Error("JSON was null. Check for previous error messages.");
                    MessageHelpers.ShowErrorMessage(GetStringResource("MsgText_Error_JsonNull2"), MessageHelpers.ErrorSource.externalIP, true);
                    return;
                }

                AddGeoInfo(info);
                IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("SettingsItem_PublicInfoProvider"), GetStringResource(providerResourceKey)));

                if (string.IsNullOrEmpty(RefreshInfo.Instance.LastIPAddress))
                {
                    string? currentIP = GetIpAddress(info);
                    if (string.IsNullOrWhiteSpace(currentIP))
                    {
                        _log.Warn("Cannot save external IP address because the provider returned no address.");
                    }
                    else
                    {
                        RefreshInfo.Instance.LastIPAddress = currentIP;
                    }
                }

                if (!quiet)
                {
                    foreach (IPInfo item in IPInfo.GeoInfoList)
                    {
                        _log.Debug($"{item.Parameter} is {(UserSettings.Setting.ObfuscateLog ? ObfuscateString(item.Value!) : item.Value)}");
                    }
                }
                else
                {
                    _log.Debug($"External IP address is {(UserSettings.Setting.ObfuscateLog ? ObfuscateString(GetIpAddress(info)) : GetIpAddress(info))}");
                }
            }
            catch (Exception ex)
            {
                _log.Error(ex, "Error parsing JSON");
                if (ex.StackTrace is not null)
                {
                    _log.Error(ex.StackTrace);
                }
                _log.Error(JsonHelpers.TruncateJson(json, 500));
                string msg = string.Format(CultureInfo.InvariantCulture, MsgTextErrorJsonParsing2, ex.Message);
                MessageHelpers.ShowErrorMessage(msg, MessageHelpers.ErrorSource.externalIP, true);
            }
        });
    }

    /// <summary>
    /// Adds the geolocation information to the GeoInfoList based on the provider type.
    /// </summary>
    /// <typeparam name="T">The type of the provider.</typeparam>
    /// <param name="info">The deserialized provider information.</param>
    private static void AddGeoInfo<T>(T info) where T : class
    {
        try
        {
            switch (info)
            {
                case IpApiCom ipApiCom:
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_IpAddress"), ipApiCom.IpAddress));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_City"), ipApiCom.City));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_State"), ipApiCom.State));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_PostalCode"), ipApiCom.Zip));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_Country"), ipApiCom.Country));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_CountryCode"), ipApiCom.CountryCode));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_Continent"), ipApiCom.Continent));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_Longitude"), ipApiCom.Lon.ToString(CultureInfo.InvariantCulture)));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_Latitude"), ipApiCom.Lat.ToString(CultureInfo.InvariantCulture)));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_TimeZone"), ipApiCom.TimeZone));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_UTCOffset"), ConvertOffset(ipApiCom.Offset)));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_Provider"), ipApiCom.Isp));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_ASNumber"), ipApiCom.AS));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_ASName"), ipApiCom.ASName));
                    break;
                case SeeIP seeIp:
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_IpAddress"), seeIp.IpAddress));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_City"), seeIp.City));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_State"), seeIp.Region));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_State"), seeIp.Region_Code));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_Country"), seeIp.Country));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_CountryCode"), seeIp.Country_Code));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_PostalCode"), seeIp.Postal_Code));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_ContinentCode"), seeIp.Continent_Code));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_Longitude"), seeIp.Longitude.ToString(CultureInfo.InvariantCulture)));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_Latitude"), seeIp.Latitude.ToString(CultureInfo.InvariantCulture)));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_TimeZone"), seeIp.TimeZone));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_UTCOffset"), ConvertOffset(seeIp.Offset)));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_ASNumber"), seeIp.ASN.ToString(CultureInfo.InvariantCulture)));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_Organization"), seeIp.Organization));
                    break;
                case FreeIpApi freeIpApi:
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_IpAddress"), freeIpApi.IpAddress));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_City"), freeIpApi.CityName));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_State"), freeIpApi.RegionName));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_Country"), freeIpApi.CountryName));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_CountryCode"), freeIpApi.CountryCode));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_Continent"), freeIpApi.Continent));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_Longitude"), freeIpApi.Longitude.ToString(CultureInfo.InvariantCulture)));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_Latitude"), freeIpApi.Latitude.ToString(CultureInfo.InvariantCulture)));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_IpType"), $"IPv{freeIpApi.IpVersion}"));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_ASNumber"), freeIpApi.ASN.ToString(CultureInfo.InvariantCulture)));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_Organization"), freeIpApi.AsnOrganization));
                    break;
                case IP2Location ip2Location:
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_IpAddress"), ip2Location.IpAddress));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_City"), ip2Location.City_Name));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_State"), ip2Location.Region_Name));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_Country"), ip2Location.Country_Name));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_CountryCode"), ip2Location.Country_Code));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_PostalCode"), ip2Location.Zip_Code));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_Latitude"), ip2Location.Latitude.ToString(CultureInfo.InvariantCulture)));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_Longitude"), ip2Location.Longitude.ToString(CultureInfo.InvariantCulture)));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_UTCOffset"), ip2Location.Time_Zone));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_ASName"), ip2Location.AS));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_ASNumber"), ip2Location.ASN));
                    IPInfo.GeoInfoList.Add(new IPInfo(GetStringResource("External_IsProxy"), ip2Location.Is_Proxy.ToYesNoString()));
                    break;
            }
            if (UserSettings.Setting.HideEmptyEntries)
            {
                foreach (IPInfo entry in (List<IPInfo>)[.. IPInfo.GeoInfoList.Where(entry => string.IsNullOrEmpty(entry.Value))])
                {
                    _log.Warn($"Removing entry for \"{entry.Parameter}\" because value is null or empty.");
                    _ = IPInfo.GeoInfoList.Remove(entry);
                }
            }
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Error adding to GeoInfoList");
            if (ex.StackTrace is not null)
            {
                _log.Error(ex.StackTrace);
            }
        }
    }
    #endregion Process Json based on which provider was used

    #region Get IP Address
    /// <summary>
    /// Gets the IP address from the provider information.
    /// </summary>
    /// <typeparam name="T">The type of the provider.</typeparam>
    /// <param name="info">The provider information.</param>
    /// <returns>The IP address as a string.</returns>
    private static string GetIpAddress<T>(T info) where T : class
    {
        try
        {
            switch (info)
            {
                case IpApiCom ipApiCom:
                    return ipApiCom.IpAddress;
                case SeeIP seeIp:
                    return seeIp.IpAddress;
                case FreeIpApi freeIpApi:
                    return freeIpApi.IpAddress;
                case IP2Location ip2Location:
                    return ip2Location.IpAddress;
                default:
                    // Shouldn't ever get here.
                    _log.Warn("Could not get IP address because provider is unknown.");
                    return string.Empty;
            }
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Error getting IP address");
            _log.Error($"Provider: {info.GetType().Name}");
            if (ex.StackTrace is not null)
            {
                _log.Error(ex.StackTrace);
            }
            return string.Empty;
        }
    }
    #endregion Get IP Address

    #region Log IP info
    /// <summary>
    /// Writes the external IP information to a log file (not the application log).
    /// </summary>
    /// <param name="json">JSON string containing public IP info</param>
    /// <remarks>It is assumed that the user wants to log actual IP information and not obfuscated data.</remarks>
    public static void LogIPInfo(string json)
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            try
            {
                JsonSerializerOptions opts = new()
                {
                    PropertyNameCaseInsensitive = true
                };

                switch (UserSettings.Setting.InfoProvider)
                {
                    case PublicInfoProvider.IpApiCom:
                        LogIpApiComInfo(JsonSerializer.Deserialize<IpApiCom>(json, opts));
                        break;
                    case PublicInfoProvider.SeeIP:
                        LogSeeIpInfo(JsonSerializer.Deserialize<SeeIP>(json, opts));
                        break;
                    case PublicInfoProvider.FreeIpApi:
                        LogFreeIpApiInfo(JsonSerializer.Deserialize<FreeIpApi>(json, opts));
                        break;
                    case PublicInfoProvider.IP2Location:
                        LogIP2LocationInfo(JsonSerializer.Deserialize<IP2Location>(json, opts));
                        break;
                    default:
                        throw new InvalidOperationException("Invalid InfoProvider");
                }
                _log.Info($"External IP info logged to {GetPermanentLogFilePath()}");
            }
            catch (Exception ex)
            {
                _log.Error(ex, "Error while attempting to log IP information");
                _logPerm.Error(ex, GetStringResource("MsgText_Error_Logging"));
            }
        });
    }

    private static void LogIpApiComInfo(IpApiCom? info)
    {
        if (info == null)
            return;

        if (string.Equals(info.Status, "success", StringComparison.OrdinalIgnoreCase))
        {
            StringBuilder sb = new();
            sb.Append(' ').AppendFormat(CultureInfo.InvariantCulture, "{0,-16}", info.IpAddress)
              .Append("  ").AppendFormat(CultureInfo.InvariantCulture, "{0,-10}", info.City)
              .Append("  ").AppendFormat(CultureInfo.InvariantCulture, "{0,-12}", info.State)
              .Append("  ").AppendFormat(CultureInfo.InvariantCulture, "{0,-5}", info.Zip)
              .Append("  ").AppendFormat(CultureInfo.InvariantCulture, "{0,9}", info.Lat)
              .Append("  ").AppendFormat(CultureInfo.InvariantCulture, "{0,9}", info.Lon)
              .Append("  ").AppendFormat(CultureInfo.InvariantCulture, "{0,-25}", info.Isp)
              .Append("  ").AppendLine(info.AS);
            _logPerm.Info(sb.ToString().TrimEnd('\n', '\r'));
        }
        else
        {
            _log.Error(info.Message);
            _logPerm.Error($" {info.Status,-16}  {info.Message}");
        }
    }

    private static void LogSeeIpInfo(SeeIP? info)
    {
        if (info == null)
            return;

        StringBuilder sb = new();
        sb.Append(' ').AppendFormat(CultureInfo.InvariantCulture, "{0,-16}", info.IpAddress)
          .Append("  ").AppendFormat(CultureInfo.InvariantCulture, "{0,-10}", info.City)
          .Append("  ").AppendFormat(CultureInfo.InvariantCulture, "{0,-12}", info.Region)
          .Append("  ").AppendFormat(CultureInfo.InvariantCulture, "{0,-5}", info.Postal_Code)
          .Append("  ").AppendFormat(CultureInfo.InvariantCulture, "{0,9}", Math.Round(info.Latitude, 4))
          .Append("  ").AppendFormat(CultureInfo.InvariantCulture, "{0,9}", Math.Round(info.Longitude, 4))
          .Append("  ").AppendLine(info.Organization);
        _logPerm.Info(sb.ToString().TrimEnd('\n', '\r'));
    }

    private static void LogFreeIpApiInfo(FreeIpApi? info)
    {
        if (info == null)
            return;

        StringBuilder sb = new();
        sb.Append(' ').AppendFormat(CultureInfo.InvariantCulture, "{0,-16}", info.IpAddress)
          .Append("  ").AppendFormat(CultureInfo.InvariantCulture, "{0,-10}", info.CityName)
          .Append("  ").AppendFormat(CultureInfo.InvariantCulture, "{0,-12}", info.RegionName)
          .Append("  ").AppendFormat(CultureInfo.InvariantCulture, "{0,-5}", "n/a")
          .Append("  ").AppendFormat(CultureInfo.InvariantCulture, "{0,9}", Math.Round(info.Latitude, 4))
          .Append("  ").AppendFormat(CultureInfo.InvariantCulture, "{0,9}", Math.Round(info.Longitude, 4));
        _logPerm.Info(sb.ToString().TrimEnd('\n', '\r'));
    }

    private static void LogIP2LocationInfo(IP2Location? info)
    {
        if (info == null)
            return;

        StringBuilder sb = new();
        sb.Append(' ').AppendFormat(CultureInfo.InvariantCulture, "{0,-16}", info.IpAddress)
          .Append("  ").AppendFormat(CultureInfo.InvariantCulture, "{0,-10}", info.City_Name)
          .Append("  ").AppendFormat(CultureInfo.InvariantCulture, "{0,-12}", info.Region_Name)
          .Append("  ").AppendFormat(CultureInfo.InvariantCulture, "{0,-5}", info.Zip_Code)
          .Append("  ").AppendFormat(CultureInfo.InvariantCulture, "{0,9}", Math.Round(info.Latitude, 4))
          .Append("  ").AppendFormat(CultureInfo.InvariantCulture, "{0,9}", Math.Round(info.Longitude, 4))
          .Append("  ").AppendLine(info.AS);
        _logPerm.Info(sb.ToString().TrimEnd('\n', '\r'));
    }
    #endregion Log IP info

    #region Convert offset from seconds to hours and minutes
    /// <summary>
    /// Converts the offset value in the JSON to a more readable format.
    /// </summary>
    /// <param name="offset">The offset from UTC.</param>
    /// <returns>Offset from UTC as a string. </returns>
    private static string ConvertOffset(int offset)
    {
        string sign = "+";
        if (offset < 0)
        {
            offset = Math.Abs(offset);
            sign = "-";
        }
        TimeSpan ts = TimeSpan.FromSeconds(offset);
        string time = ts.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
        return sign + time;
    }

    #endregion Convert offset from seconds to hours and minutes

    #region Obfuscate IP info
    /// <summary>
    /// Obfuscate a string by replacing letters with X, and numbers with #.
    /// Special characters are left unaltered.
    /// </summary>
    /// <param name="unalteredString">String to obfuscate.</param>
    /// <returns>Obfuscated string. If the string is null or empty, <c>string.Empty</c> will be returned.</returns>
    public static string ObfuscateString(string unalteredString)
    {
        if (string.IsNullOrEmpty(unalteredString))
        {
            return string.Empty;
        }

        StringBuilder obfuscatedString = new();
        foreach (char c in unalteredString)
        {
            if (char.IsDigit(c))
            {
                obfuscatedString.Append('#');
            }
            else if (char.IsLetter(c))
            {
                obfuscatedString.Append('X');
            }
            else
            {
                obfuscatedString.Append(c);
            }
        }
        return obfuscatedString.ToString();
    }

    #endregion Obfuscate IP info

    #region Clear external geolocation info
    /// <summary>
    /// Clears the ObservableCollection used to hold the external geolocation info.
    /// </summary>
    public static void ClearGeoInfoList()
    {
        if (IPInfo.GeoInfoList.Count > 0)
        {
            Application.Current.Dispatcher.Invoke(IPInfo.GeoInfoList.Clear);
        }
    }
    #endregion Clear external geolocation info

    #region Check the returned JSON
    /// <summary>
    /// Checks if the returned JSON is valid.
    /// </summary>
    /// <param name="url">The URL from which the JSON was retrieved.</param>
    /// <param name="returnedText">The JSON text to validate.</param>
    /// <returns><see langword="true"/> if the JSON is valid, otherwise <see langword="false"/>.</returns>
    private static bool CheckJson(string url, string returnedText)
    {
        if (!JsonHelpers.IsValid(returnedText))
        {
            _log.Error(GetStringResource("MsgText_Error_JsonParsing2"));
            _log.Error($"The url is: {url}");
            _log.Error(JsonHelpers.TruncateJson(returnedText, 2500));
            MessageHelpers.ShowErrorMessage(GetStringResource("MsgText_Error_JsonParsing2"), MessageHelpers.ErrorSource.externalIP, true);
            MessageHelpers.ShowErrorMessage(GetStringResource("MsgText_Error_SeeLog"), MessageHelpers.ErrorSource.externalIP, false);
            return false;
        }
        return true;
    }
    #endregion Check the returned JSON

    #region Extract IP address from JSON
    /// <summary>
    /// Extracts the IP address from the returned JSON based on the configured provider.
    /// </summary>
    /// <param name="json">The JSON string containing the IP information.</param>
    /// <returns>The extracted IP address, or an empty string if extraction fails.</returns>
    private static string ExtractIpFromJson(string json)
    {
        try
        {
            JsonSerializerOptions opts = new()
            {
                PropertyNameCaseInsensitive = true
            };

            switch (UserSettings.Setting.InfoProvider)
            {
                case PublicInfoProvider.IpApiCom:
                    {
                        IpApiCom? info = JsonSerializer.Deserialize<IpApiCom>(json, opts);
                        return info?.IpAddress ?? string.Empty;
                    }
                case PublicInfoProvider.SeeIP:
                    {
                        SeeIP? info = JsonSerializer.Deserialize<SeeIP>(json, opts);
                        return info?.IpAddress ?? string.Empty;
                    }
                case PublicInfoProvider.FreeIpApi:
                    {
                        FreeIpApi? info = JsonSerializer.Deserialize<FreeIpApi>(json, opts);
                        return info?.IpAddress ?? string.Empty;
                    }
                case PublicInfoProvider.IP2Location:
                    {
                        IP2Location? info = JsonSerializer.Deserialize<IP2Location>(json, opts);
                        return info?.IpAddress ?? string.Empty;
                    }
                default:
                    _log.Warn("Unknown provider when attempting to extract IP address.");
                    return string.Empty;
            }
        }
        catch (Exception ex)
        {
            _log.Warn(ex, "Error extracting IP address from JSON during IPv6 check");
            return string.Empty;
        }
    }
    #endregion Extract IP address from JSON

    #region Check if IP address is IPv6
    /// <summary>
    /// Determines if the given IP address is an IPv6 address.
    /// </summary>
    /// <param name="ipAddress">The IP address string to check.</param>
    /// <returns><see langword="true"/> if the address is IPv6, <see langword="false"/> if IPv4 or invalid.</returns>
    private static bool IsIpv6Address(string ipAddress)
    {
        if (string.IsNullOrWhiteSpace(ipAddress))
        {
            return false;
        }

        if (IPAddress.TryParse(ipAddress, out IPAddress? parsedAddress))
        {
            return parsedAddress.AddressFamily == AddressFamily.InterNetworkV6;
        }

        return false;
    }
    #endregion Check if IP address is IPv6

    #region Show the last refresh time
    /// <summary>
    /// Adds the last refresh time to the GeoInfoList if the setting is enabled.
    /// </summary>
    private static void ShowLastRefresh()
    {
        if (UserSettings.Setting.ShowLastRefresh)
        {
            Application.Current.Dispatcher.Invoke(static () =>
            {
                DateTime localLastUpdated = LastUpdated.Kind == DateTimeKind.Utc
                    ? LastUpdated.ToLocalTime()
                    : LastUpdated;

                if (LastUpdated == DateTime.MinValue)
                {

                    IPInfo.GeoInfoList.Add(new IPInfo(
                        GetStringResource("External_LastRefresh"),
                        GetStringResource("MsgText_ExternalUnknown")));
                    return;
                }

                IPInfo.GeoInfoList.Add(new IPInfo(
                    GetStringResource("External_LastRefresh"),
                    localLastUpdated.ToString(CultureInfo.CurrentCulture)));
            });
        }
    }
    #endregion Show the last refresh time

    #region Save Latest JSON to File
    /// <summary>
    /// Saves the latest raw external JSON to a file.
    /// This can be used to diagnose unexpected output on the External page.
    /// </summary>
    public static void SaveLatestJsonToFile()
    {
        // Ensure there is JSON to save
        if (string.IsNullOrWhiteSpace(LatestRawExternalJson))
        {
            _ = MessageBox.Show(GetStringResource("MsgText_Error_NoExternalJSON"),
                                GetStringResource("MsgText_Error_Caption"),
                                MessageBoxButton.OK,
                                MessageBoxImage.Information);
            return;
        }

        string providerName = UserSettings.Setting.InfoProvider.ToString();

        // Configure and show the SaveFileDialog
        SaveFileDialog saveFileDialog = new()
        {
            Title = "Save External IP JSON",
            Filter = "JSON Files (*.json)|*.json|Text Files (*.txt)|*.txt|All Files (*.*)|*.*",
            DefaultExt = "json",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            FileName = providerName + ".json"
        };

        bool? result = saveFileDialog.ShowDialog();

        if (result == true)
        {
            try
            {
                JsonElement jsonElement = JsonSerializer.Deserialize<JsonElement>(LatestRawExternalJson);
                string prettyJson = JsonSerializer.Serialize(jsonElement, JsonHelpers.JsonOptions);
                prettyJson = System.Text.RegularExpressions.Regex.Unescape(prettyJson);
                File.WriteAllText(saveFileDialog.FileName, prettyJson);
            }
            catch (Exception ex)
            {
                string msg = string.Format(CultureInfo.InvariantCulture, MsgTextErrorSavingFile, saveFileDialog.FileName);
                _ = MessageBox.Show($"{msg}\n\n{ex.Message}",
                                    GetStringResource("MsgText_Error_Caption"),
                                    MessageBoxButton.OK,
                                    MessageBoxImage.Error);
            }
        }
    }
    #endregion Save Latest JSON to File

    #region CancellationTokenSource management
    /// <summary>
    /// Cancels the external info request.
    /// </summary>
    /// <param name="reason">The reason for cancellation.</param>
    /// <returns><see langword="true"/> if the request was successfully canceled, <see langword="false"/> otherwise.</returns>
    public static bool CancelExternalInfoRequest(string reason)
    {
        CancellationTokenSource? cts;

        lock (_externalRequestLock)
        {
            cts = _externalRequestCancellation;
        }

        if (cts is null)
        {
            return false;
        }

        _log.Info($"Canceling external IP request. Reason: {reason}");

        try
        {
            cts.Cancel();
            MessageHelpers.ShowErrorMessage(GetStringResource("MsgText_ExternalRequestCanceled"), MessageHelpers.ErrorSource.externalIP, false);
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Begins the external info request and creates a linked CancellationTokenSource.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token to link.</param>
    /// <returns>The linked CancellationTokenSource.</returns>
    private static CancellationTokenSource BeginExternalInfoRequest(CancellationToken cancellationToken)
    {
        CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        lock (_externalRequestLock)
        {
            _externalRequestCancellation = linkedCts;
        }

        return linkedCts;
    }

    /// <summary>
    /// Ends the external info request and disposes of the linked CancellationTokenSource.
    /// </summary>
    /// <param name="linkedCts">The linked CancellationTokenSource to dispose.</param>
    private static void EndExternalInfoRequest(CancellationTokenSource linkedCts)
    {
        lock (_externalRequestLock)
        {
            if (ReferenceEquals(_externalRequestCancellation, linkedCts))
            {
                _externalRequestCancellation = null;
            }
        }

        linkedCts.Dispose();
    }
    #endregion CancellationTokenSource management
}
