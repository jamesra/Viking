using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Duende.IdentityModel.Client;
using Viking.Common;
using Viking.Tokens;
using Viking.UI.WPF.Models;
using Viking.UI.WPF.Services;

namespace Viking.UI.WPF.ViewModels
{
    public class SegmentationServiceSelectionViewModel : INotifyPropertyChanged
    {
        /// <summary>Status shown when there is no sign-in token, so the service list cannot be fetched.</summary>
        public const string NotSignedInMessage =
            "You are not signed in, so Viking cannot list the segmentation services. Restart Viking and log in, " +
            "or type a service address under \"Advanced: Enter Segmentation Service Endpoint Manually\".";

        private readonly TokenResponse _bearerToken;
        private readonly string _identityServerUrl;
        private readonly string _preselectedEndpoint;

        private bool _isLoading;
        private string _statusMessage;
        private SegmentationServiceTreeNode _selectedService;
        private string _manualServiceEndpoint;
        private bool _showManualEntry;
        private readonly TaskCompletionSource<bool> _loadCompletedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private CancellationTokenSource _liveRefreshCts;

        /// <summary>Pause between live status refreshes while the picker is shown. Servers cache their answer for the same second.</summary>
        internal static TimeSpan LiveRefreshInterval { get; set; } = TimeSpan.FromSeconds(1);

        /// <summary>An offline server is re-checked on every Nth refresh only, not every second.</summary>
        public const int OfflineRecheckEveryRefreshes = 5;

        public SegmentationServiceSelectionViewModel(TokenResponse bearerToken, string identityServerUrl, string preselectedEndpoint = null, Dictionary<long, object> preloadedServices = null)
        {
            _bearerToken = bearerToken;
            _identityServerUrl = identityServerUrl;
            _preselectedEndpoint = preselectedEndpoint;

            ServiceNodes = [];
            RecentServices = [];

            SelectCommand = new RelayCommand(SelectService, () => CanSelect);
            NoneCommand = new RelayCommand(SelectNone);
            CancelCommand = new RelayCommand(Cancel);
            LoadServicesCommand = new RelayCommand(async () => await LoadServicesAsync());
            CopyEndpointCommand = new RelayCommand(CopyEndpointToClipboard, () => !string.IsNullOrWhiteSpace(SelectedServiceEndpoint));

            if (preloadedServices != null && preloadedServices.Count > 0)
            {
                PopulateServiceNodesFromDict(preloadedServices);
                IsLoading = false;
                StatusMessage = $"Loaded {preloadedServices.Count} segmentation service(s)";
                if (!string.IsNullOrWhiteSpace(_preselectedEndpoint))
                {
                    PreselectService(_preselectedEndpoint);
                }
                _ = ProbeAndRankAsync();
                _loadCompletedTcs.TrySetResult(true);
            }
            else if (_bearerToken != null)
            {
                _ = LoadServicesAsync();
            }
            else
            {
                StatusMessage = NotSignedInMessage;
                ShowManualEntry = true;
                _loadCompletedTcs.TrySetResult(true);
            }

            // Before the list arrives (or when there is none) the saved address is the manual entry. With a preloaded
            // list, PreselectService above has already decided, including flagging an address Identity no longer lists.
            if (!string.IsNullOrWhiteSpace(_preselectedEndpoint) && ServiceNodes.Count == 0)
            {
                ManualServiceEndpoint = _preselectedEndpoint;
            }
        }

        /// <summary>
        /// Returns a task that completes when the initial load of segmentation services (from web service or preloaded data) has finished.
        /// </summary>
        public Task WhenServicesLoadedAsync() => _loadCompletedTcs.Task;

        public ObservableCollection<SegmentationServiceTreeNode> ServiceNodes { get; }
        public ObservableCollection<SegmentationServiceInfo> RecentServices { get; }

        public bool IsLoading
        {
            get => _isLoading;
            set
            {
                if (_isLoading != value)
                {
                    _isLoading = value;
                    OnPropertyChanged();
                    (SelectCommand as RelayCommand)?.RaiseCanExecuteChanged();
                }
            }
        }

        public string StatusMessage
        {
            get => _statusMessage;
            set
            {
                if (_statusMessage != value)
                {
                    _statusMessage = value;
                    OnPropertyChanged();
                }
            }
        }

        public SegmentationServiceTreeNode SelectedService
        {
            get => _selectedService;
            set
            {
                // An offline server cannot be chosen: it is listed, grayed, but never becomes the selection.
                if (value?.Service?.IsUnreachable == true)
                {
                    return;
                }

                if (_selectedService != value)
                {
                    _selectedService = value;
                    if (!string.IsNullOrWhiteSpace(_manualServiceEndpoint) && value?.Service != null)
                    {
                        ManualServiceEndpoint = string.Empty;
                    }
                    OnPropertyChanged();
                    // Notify that SelectedServiceEndpoint has changed
                    OnPropertyChanged(nameof(SelectedServiceEndpoint));
                    // Raise command changed events to update button states
                    (SelectCommand as RelayCommand)?.RaiseCanExecuteChanged();
                    (CopyEndpointCommand as RelayCommand)?.RaiseCanExecuteChanged();
                }
            }
        }

        public string SelectedServiceEndpoint
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(ManualServiceEndpoint))
                {
                    return ManualServiceEndpoint;
                }

                return SelectedService?.Service?.Endpoint ?? string.Empty;
            }
        }

        public string ManualServiceEndpoint
        {
            get => _manualServiceEndpoint;
            set
            {
                if (_manualServiceEndpoint != value)
                {
                    _manualServiceEndpoint = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(SelectedServiceEndpoint));
                    (SelectCommand as RelayCommand)?.RaiseCanExecuteChanged();
                    (CopyEndpointCommand as RelayCommand)?.RaiseCanExecuteChanged();
                }
            }
        }

        public bool ShowManualEntry
        {
            get => _showManualEntry;
            set
            {
                if (_showManualEntry != value)
                {
                    _showManualEntry = value;
                    OnPropertyChanged();
                }
            }
        }

        public ICommand SelectCommand { get; }
        public ICommand NoneCommand { get; }
        public ICommand CancelCommand { get; }
        public ICommand LoadServicesCommand { get; }
        public ICommand CopyEndpointCommand { get; }

        private bool CanSelect
        {
            get
            {
                // Use SelectedServiceEndpoint which handles both manual entry and selected service endpoint.
                // A listed server that has gone offline cannot be selected (a typed endpoint is the user's call).
                bool selectedIsOffline = string.IsNullOrWhiteSpace(ManualServiceEndpoint) && SelectedService?.Service?.IsUnreachable == true;
                bool canSelect = !IsLoading && !selectedIsOffline && !string.IsNullOrWhiteSpace(SelectedServiceEndpoint);
                Trace.WriteLine($"[SegmentationSelection] CanSelect check - IsLoading: {IsLoading}, SelectedServiceEndpoint: '{SelectedServiceEndpoint}', Result: {canSelect}");
                return canSelect;
            }
        }

        public event EventHandler<SegmentationServiceSelectedEventArgs> SegmentationServiceSelected;
        public event EventHandler SegmentationSelectionSkipped;
        public event EventHandler SelectionCancelled;
        public event PropertyChangedEventHandler PropertyChanged;

        public void AddRecentService(string endpoint, string name)
        {
            if (string.IsNullOrWhiteSpace(endpoint))
            {
                return;
            }

            SegmentationServiceInfo serviceInfo = new()
            {
                Endpoint = endpoint,
                Name = string.IsNullOrWhiteSpace(name) ? endpoint : name,
                Description = string.Empty
            };

            RecentServices.Add(serviceInfo);
        }

        public void SelectMostRecentServiceIfAvailable()
        {
            if (RecentServices.Count > 0)
            {
                var mostRecent = RecentServices[0];
                SelectedService = new SegmentationServiceTreeNode
                {
                    Service = mostRecent,
                    Name = mostRecent.Name,
                    IsCategory = false
                };
            }
        }

        /// <summary>Text shown in the picker for a saved address Identity no longer lists.</summary>
        public static string UnlistedEndpointMessage(string endpoint) =>
            $"Your last service, {endpoint}, is not listed by Identity (retired?). Pick another, or type it under " +
            "\"Advanced\" to use it anyway.";

        private string _unlistedSavedEndpoint;

        /// <summary>
        /// The saved (last-used or linked) address when Identity lists segmentation services but not this one, else null.
        /// It is not preselected; a launch that would have used it shows the picker instead (<see cref="SavedEndpointNeedsPicker"/>).
        /// </summary>
        public string UnlistedSavedEndpoint
        {
            get => _unlistedSavedEndpoint;
            private set
            {
                if (_unlistedSavedEndpoint != value)
                {
                    _unlistedSavedEndpoint = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(UnlistedSavedEndpointWarning));
                    OnPropertyChanged(nameof(SavedEndpointNeedsPicker));
                }
            }
        }

        /// <summary>The picker's warning line for <see cref="UnlistedSavedEndpoint"/>, empty when there is none.</summary>
        public string UnlistedSavedEndpointWarning =>
            string.IsNullOrWhiteSpace(_unlistedSavedEndpoint) ? string.Empty : UnlistedEndpointMessage(_unlistedSavedEndpoint);

        /// <summary>True when a launch (link or launch code) must ask instead of connecting to the saved address.</summary>
        public bool SavedEndpointNeedsPicker => !string.IsNullOrWhiteSpace(_unlistedSavedEndpoint);

        private bool ListsAnyService =>
            ServiceNodes.SelectMany(NodesWithDescendants).Any(n => !string.IsNullOrWhiteSpace(n.Service?.Endpoint));

        public void PreselectService(string endpoint)
        {
            if (string.IsNullOrWhiteSpace(endpoint))
            {
                return;
            }

            ManualServiceEndpoint = endpoint;

            var node = ServiceNodes
                .SelectMany(NodesWithDescendants)
                .FirstOrDefault(n => string.Equals(n.Service?.Endpoint, endpoint, StringComparison.OrdinalIgnoreCase));

            UnlistedSavedEndpoint = null;
            if (node is null && ListsAnyService)
            {
                // Identity lists services but not this one: it was probably retired. Keep it visible (a user may run a
                // local test server on purpose) but don't preselect it, or Select would connect to a dead address.
                ManualServiceEndpoint = string.Empty;
                UnlistedSavedEndpoint = endpoint;
                return;
            }

            if (node != null)
            {
                // The listed server decides: an offline one is not preselected, and its endpoint is not kept as a
                // manual entry either, or Select would still connect to it.
                ManualServiceEndpoint = string.Empty;
                if (!node.Service.IsUnreachable)
                {
                    SelectedService = node;
                }
            }
        }

        private IEnumerable<SegmentationServiceTreeNode> NodesWithDescendants(SegmentationServiceTreeNode node)
        {
            yield return node;
            if (node.Children != null)
            {
                foreach (var child in node.Children.SelectMany(NodesWithDescendants))
                {
                    yield return child;
                }
            }
        }

        private async Task LoadServicesAsync()
        {
            if (_bearerToken is null)
            {
                StatusMessage = NotSignedInMessage;
                return;
            }

            IsLoading = true;
            StatusMessage = "Loading segmentation services...";

            try
            {
                if (!Uri.TryCreate(_identityServerUrl, UriKind.Absolute, out var identityUri))
                {
                    StatusMessage = "Invalid Identity Server URL";
                    return;
                }

                var identityApiUri = IdentityEndpoints.FromIdentityServer(identityUri);

                Trace.WriteLine($"[SegmentationSelection] Identity Server URL: {identityUri}");
                Trace.WriteLine($"[SegmentationSelection] Identity API URL: {identityApiUri}");
                Trace.WriteLine($"[SegmentationSelection] Endpoint: {new Uri(identityApiUri, "Permissions/AccessibleSegmentationServices")}");

                IdentityApiHelper helper = new()
                {
                    IdentityApiURL = identityApiUri
                };

                var servicesDict = await helper.RetrieveUserAccessibleSegmentationServices(_bearerToken);

                if (servicesDict is null || servicesDict.Count == 0)
                {
                    StatusMessage = "No segmentation services available. Use manual entry or recent services.";
                    return;
                }

                ServiceNodes.Clear();
                PopulateServiceNodesFromDict(servicesDict);
                StatusMessage = $"Loaded {servicesDict.Count} segmentation service(s)";

                if (!string.IsNullOrWhiteSpace(_preselectedEndpoint))
                {
                    PreselectService(_preselectedEndpoint);
                }

                await ProbeAndRankAsync();
            }
            catch (System.Net.Http.HttpRequestException httpEx) when (httpEx.Message.Contains("404"))
            {
                StatusMessage = "Segmentation service list unavailable. Use manual entry or recent services.";
                Trace.WriteLine($"Segmentation services API not available (404): {httpEx.Message}");
                ShowManualEntry = true;
            }
            catch (Exception ex)
            {
                StatusMessage = "Cannot load segmentation services from server. Use manual entry or recent services.";
                Trace.WriteLine($"Error loading segmentation services: {ex}");
                ShowManualEntry = true;
            }
            finally
            {
                IsLoading = false;
                _loadCompletedTcs.TrySetResult(true);
            }
        }

        private void PopulateServiceNodesFromDict(Dictionary<long, object> servicesDict)
        {
            foreach (var kvp in servicesDict.OrderBy(kvp => kvp.Value, new SegmentationServiceComparer()))
            {
                try
                {
                    var serviceInfo = ParseServiceData(kvp.Key, kvp.Value);

                    if (string.IsNullOrWhiteSpace(serviceInfo.Endpoint))
                    {
                        Trace.WriteLine($"[SegmentationSelection] WARNING: Service {kvp.Key} ({serviceInfo.Name}) has no endpoint!");
                    }

                    SegmentationServiceTreeNode node = new()
                    {
                        Name = serviceInfo.Name,
                        Service = serviceInfo,
                        IsCategory = false
                    };

                    ServiceNodes.Add(node);
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"Error parsing segmentation service {kvp.Key}: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Pings GetServerStatus on each endpoint and reorders the list: reachable, lowest load first.
        /// Unreachable servers stay in the list (grayed) so the user can still pick them.
        /// </summary>
        private async Task ProbeAndRankAsync()
        {
            var services = ServiceNodes
                .Select(node => node.Service)
                .Where(service => service != null && !string.IsNullOrWhiteSpace(service.Endpoint))
                .ToList();

            if (services.Count == 0)
            {
                return;
            }

            foreach (var service in services)
            {
                service.IsProbing = true;
            }

            StatusMessage = "Checking which segmentation servers are up…";

            var probes = services.Select(async service =>
            {
                var result = await SegmentationServerStatusProbe.ProbeAsync(service.Endpoint, CancellationToken.None);
                return (service, result);
            });

            (SegmentationServiceInfo service, SegmentationServerProbeResult result)[] completed;
            try
            {
                completed = await Task.WhenAll(probes);
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[SegmentationSelection] Probe batch failed: {ex}");
                foreach (var service in services)
                {
                    service.IsProbing = false;
                    service.HasProbeCompleted = true;
                    service.IsReachable = false;
                }
                return;
            }

            RunOnUi(() =>
            {
                foreach (var (service, result) in completed)
                {
                    ApplyProbeResult(service, result);
                }

                ApplyPreferenceOrder();
                StatusMessage = ReachabilityStatus();
            });
        }

        /// <summary>True while the picker is refreshing each server's model and load every second.</summary>
        public bool IsLiveRefreshRunning => _liveRefreshCts != null;

        /// <summary>
        /// Starts refreshing each server's model and load columns about once a second (the picker control calls this when
        /// it is shown). The order of the list is not changed by a refresh, so rows do not move under the mouse; only the
        /// first probe ranks them. Offline servers are re-checked every few seconds. Calling it twice is harmless.
        /// </summary>
        public void StartLiveRefresh()
        {
            if (_liveRefreshCts != null)
            {
                return;
            }

            _liveRefreshCts = new CancellationTokenSource();
            _ = LiveRefreshLoopAsync(_liveRefreshCts.Token);
        }

        /// <summary>Stops the live refresh (the picker control calls this when it is hidden or unloaded).</summary>
        public void StopLiveRefresh()
        {
            var cts = _liveRefreshCts;
            _liveRefreshCts = null;
            cts?.Cancel();
        }

        private async Task LiveRefreshLoopAsync(CancellationToken token)
        {
            using var monitor = new SegmentationServerStatusMonitor();
            int refresh = 0;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    // Wait first, then probe: one refresh never overlaps the next, however slow a server answers.
                    await Task.Delay(LiveRefreshInterval, token);
                    refresh++;
                    await RefreshOnceAsync(monitor.ProbeAsync, refresh, token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"[SegmentationSelection] Live status refresh failed: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// One live refresh: probes every server whose first probe has finished (an offline one only on every
        /// <see cref="OfflineRecheckEveryRefreshes"/>th refresh) and updates its columns in place.
        /// </summary>
        public async Task RefreshOnceAsync(Func<string, CancellationToken, Task<SegmentationServerProbeResult>> probe, int refresh, CancellationToken token)
        {
            bool recheckOffline = refresh % OfflineRecheckEveryRefreshes == 0;
            var services = ServiceNodes
                .Select(node => node.Service)
                .Where(service => service != null
                                  && !string.IsNullOrWhiteSpace(service.Endpoint)
                                  && service.HasProbeCompleted
                                  && !service.IsProbing
                                  && (service.IsReachable || recheckOffline))
                .Distinct()
                .ToList();

            if (services.Count == 0)
            {
                return;
            }

            var completed = await Task.WhenAll(services.Select(async service => (service, result: await probe(service.Endpoint, token))));
            if (token.IsCancellationRequested)
            {
                return;
            }

            RunOnUi(() =>
            {
                bool reachabilityChanged = false;
                foreach (var (service, result) in completed)
                {
                    reachabilityChanged |= service.IsReachable != result.IsReachable;
                    ApplyProbeResult(service, result);
                }

                if (reachabilityChanged)
                {
                    AfterReachabilityChanged();
                }
            });
        }

        private static void ApplyProbeResult(SegmentationServiceInfo service, SegmentationServerProbeResult result)
        {
            service.IsProbing = false;
            service.HasProbeCompleted = true;
            service.IsReachable = result.IsReachable;
            if (!result.IsReachable)
            {
                return;
            }

            service.ProbeLatencyMs = result.ProbeLatencyMs;
            service.InFlightRequests = result.InFlightRequests;
            service.RecentLatencyMs = result.RecentLatencyMs;
            service.InferenceWorkers = result.InferenceWorkers;
            service.Version = result.Version;
            service.ServerMessage = result.ServerMessage;
            service.ModelId = result.ModelId;
            service.ModelVersion = result.ModelVersion;
            service.ModelDisplayName = result.ModelDisplayName;
            service.TrainingDataSet = result.TrainingDataSet;
            service.ModelDescription = result.ModelDescription;
            service.CachedImages = result.CachedImages;
            service.CacheMemoryBytes = result.CacheMemoryBytes;
        }

        private void ApplyPreferenceOrder()
        {
            string selectedEndpoint = SelectedServiceEndpoint;
            var ordered = ServiceNodes
                .OrderBy(node => node.Service == null || !node.Service.IsReachable)
                .ThenBy(node => node.Service?.PreferenceScore ?? double.MaxValue)
                .ThenBy(node => node.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            ServiceNodes.Clear();
            int rank = 1;
            foreach (var node in ordered)
            {
                if (node.Service != null)
                {
                    if (node.Service.IsReachable)
                    {
                        node.Service.PreferenceRank = rank;
                        node.Service.IsPreferred = rank == 1;
                        rank++;
                    }
                    else
                    {
                        node.Service.PreferenceRank = 0;
                        node.Service.IsPreferred = false;
                    }
                }

                ServiceNodes.Add(node);
            }

            // The last-used server is selected as soon as the list loads, before anyone knows whether it is up. If the
            // probe found it offline, take that selection back.
            if (SelectedService?.Service?.IsUnreachable == true)
            {
                SelectedService = null;
            }

            if (!string.IsNullOrWhiteSpace(_preselectedEndpoint) || !string.IsNullOrWhiteSpace(selectedEndpoint))
            {
                PreselectService(string.IsNullOrWhiteSpace(_preselectedEndpoint) ? selectedEndpoint : _preselectedEndpoint);
                if (SelectedService != null || !string.IsNullOrWhiteSpace(ManualServiceEndpoint))
                {
                    return;
                }
                // The last-used server is offline: fall through to the preferred online one.
            }

            var preferred = ServiceNodes.FirstOrDefault(node => node.Service?.IsPreferred == true);
            if (preferred != null)
            {
                SelectedService = preferred;
            }
        }

        /// <summary>
        /// After a live refresh: a selected server that went offline is deselected (it cannot be chosen), the Select
        /// button is re-evaluated, and the status line keeps its reachable/offline count current.
        /// </summary>
        private void AfterReachabilityChanged()
        {
            if (SelectedService?.Service?.IsUnreachable == true)
            {
                SelectedService = null;
            }

            (SelectCommand as RelayCommand)?.RaiseCanExecuteChanged();
            StatusMessage = ReachabilityStatus();
        }

        private string ReachabilityStatus()
        {
            int reachable = ServiceNodes.Count(node => node.Service?.IsReachable == true);
            int unreachable = ServiceNodes.Count(node => node.Service?.IsUnreachable == true);
            return $"{reachable} reachable, {unreachable} offline. Listed by preference (lowest load first). Offline servers are grayed out and cannot be selected.";
        }

        private static void RunOnUi(Action action)
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.Invoke(action);
                return;
            }

            action();
        }

        private SegmentationServiceInfo ParseServiceData(long id, object data)
        {
            SegmentationServiceInfo serviceInfo = new() { Id = id };

            try
            {
                JsonElement rootElement;

                if (data is JsonElement jsonElement)
                {
                    Trace.WriteLine($"[SegmentationSelection] Parsing service {id}, JSON: {jsonElement.GetRawText()}");
                    rootElement = jsonElement;
                }
                else
                {
                    var json = JsonSerializer.Serialize(data);
                    using JsonDocument doc = JsonDocument.Parse(json);
                    rootElement = doc.RootElement;
                }

                // Extract name
                if (rootElement.TryGetProperty("name", out var nameElement))
                {
                    serviceInfo.Name = nameElement.GetString();
                }

                // Extract description
                if (rootElement.TryGetProperty("description", out var descriptionElement))
                {
                    serviceInfo.Description = descriptionElement.GetString();
                }

                // Extract endpoint - check both root level and metadata dict (case-insensitive)
                string endpoint = null;

                // First try root level (check both lowercase and capitalized)
                if (rootElement.TryGetProperty("endpoint", out var endpointElement) ||
                    rootElement.TryGetProperty("Endpoint", out endpointElement))
                {
                    endpoint = endpointElement.GetString();
                }

                // If not found, check metadata dict (check both lowercase and capitalized)
                if (string.IsNullOrWhiteSpace(endpoint) && rootElement.TryGetProperty("metadata", out var metadataElement))
                {
                    if (metadataElement.ValueKind == JsonValueKind.Object)
                    {
                        if (metadataElement.TryGetProperty("endpoint", out var metadataEndpointElement) ||
                            metadataElement.TryGetProperty("Endpoint", out metadataEndpointElement))
                        {
                            endpoint = metadataEndpointElement.GetString();
                        }
                    }
                }

                serviceInfo.Endpoint = endpoint;

                Trace.WriteLine($"[SegmentationSelection] Service {id} - Name: {serviceInfo.Name}, Endpoint: {serviceInfo.Endpoint}");
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"Error parsing segmentation service data: {ex.Message}");
            }

            if (string.IsNullOrEmpty(serviceInfo.Name))
            {
                serviceInfo.Name = $"Segmentation Service {id}";
            }

            return serviceInfo;
        }

        private void SelectService()
        {
            Trace.WriteLine($"[SegmentationSelection] SelectService called - SelectedService: {SelectedService?.Name}, Service: {SelectedService?.Service?.Name}, Endpoint: {SelectedService?.Service?.Endpoint}");
            // Prevent execution if window is already closing 

            var endpoint = SelectedServiceEndpoint;
            Trace.WriteLine($"[SegmentationSelection] SelectedServiceEndpoint: '{endpoint}'");

            if (string.IsNullOrWhiteSpace(endpoint))
            {
                StatusMessage = "Segmentation service endpoint is not available. Please enter one manually.";
                Trace.WriteLine($"[SegmentationSelection] ERROR: Endpoint is empty!");
                return;
            }

            endpoint = endpoint.Trim();

            Trace.WriteLine($"[SegmentationSelection] Firing SegmentationServiceSelected event with endpoint: {endpoint}");

            SegmentationServiceSelected?.Invoke(this, new SegmentationServiceSelectedEventArgs
            {
                Endpoint = endpoint,
                IsNone = false
            });

            Trace.WriteLine($"[SegmentationSelection] Event fired successfully");
        }

        private void SelectNone()
        {
            Trace.WriteLine("[SegmentationSelection] User opted to skip segmentation service.");

            SegmentationSelectionSkipped?.Invoke(this, EventArgs.Empty);
            /*SegmentationServiceSelected?.Invoke(this, new SegmentationServiceSelectedEventArgs
            {
                Endpoint = null,
                IsNone = true
            });*/
        }

        private void Cancel() => SelectionCancelled?.Invoke(this, EventArgs.Empty);

        private void CopyEndpointToClipboard()
        {
            if (!string.IsNullOrWhiteSpace(SelectedServiceEndpoint))
            {
                try
                {
                    System.Windows.Clipboard.SetText(SelectedServiceEndpoint);
                    StatusMessage = "Segmentation service endpoint copied to clipboard";
                }
                catch (Exception ex)
                {
                    StatusMessage = $"Failed to copy endpoint: {ex.Message}";
                    Trace.WriteLine($"Error copying endpoint to clipboard: {ex}");
                }
            }
        }

        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        private class SegmentationServiceComparer : IComparer<object>
        {
            public int Compare(object x, object y)
            {
                var nameX = ExtractName(x);
                var nameY = ExtractName(y);
                return string.Compare(nameX, nameY, StringComparison.OrdinalIgnoreCase);
            }

            private static string ExtractName(object data)
            {
                try
                {
                    if (data is JsonElement element && element.TryGetProperty("name", out var nameElement))
                    {
                        return nameElement.GetString();
                    }

                    var json = JsonSerializer.Serialize(data);
                    using JsonDocument doc = JsonDocument.Parse(json);

                    if (doc.RootElement.TryGetProperty("name", out var name))
                    {
                        return name.GetString();
                    }
                }
                catch
                {
                    // Ignore parsing errors and fall back to empty string
                }

                return string.Empty;
            }
        }
    }

    public class SegmentationServiceTreeNode : INotifyPropertyChanged
    {
        private string _name;
        private bool _isCategory;
        private SegmentationServiceInfo _service;
        private bool _isExpanded;

        public string Name
        {
            get => _name;
            set
            {
                if (_name != value)
                {
                    _name = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsCategory
        {
            get => _isCategory;
            set
            {
                if (_isCategory != value)
                {
                    _isCategory = value;
                    OnPropertyChanged();
                }
            }
        }

        public SegmentationServiceInfo Service
        {
            get => _service;
            set
            {
                if (_service != value)
                {
                    _service = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsExpanded
        {
            get => _isExpanded;
            set
            {
                if (_isExpanded != value)
                {
                    _isExpanded = value;
                    OnPropertyChanged();
                }
            }
        }

        public ObservableCollection<SegmentationServiceTreeNode> Children { get; set; }

        public event PropertyChangedEventHandler PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    }

    public class SegmentationServiceSelectedEventArgs : EventArgs
    {
        public string Endpoint { get; set; }
        public bool IsNone { get; set; }
    }
}