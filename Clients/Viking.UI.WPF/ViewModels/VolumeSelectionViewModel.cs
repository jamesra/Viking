using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Duende.IdentityModel.Client;
using Viking.Common;
using Viking.Tokens;
using Viking.UI.WPF.Models;

namespace Viking.UI.WPF.ViewModels
{
    public class VolumeSelectionViewModel : INotifyPropertyChanged
    {
        private readonly TokenResponse _bearerToken;
        private readonly string _identityServerUrl;
        private bool _isLoading;
        private string _statusMessage;
        private VolumeTreeNode _selectedVolume;
        private string _manualVolumeUrl;
        private bool _showManualEntry;

        public VolumeSelectionViewModel(TokenResponse bearerToken, string identityServerUrl)
        {
            _bearerToken = bearerToken;
            _identityServerUrl = identityServerUrl;

            OrganizationNodes = [];
            RecentVolumes = [];

            SelectCommand = new RelayCommand(SelectVolume, () => CanSelect);
            CancelCommand = new RelayCommand(Cancel);
            LoadVolumesCommand = new RelayCommand(async () => await LoadVolumesAsync());
            CopyUrlCommand = new RelayCommand(CopyUrlToClipboard, () => !string.IsNullOrWhiteSpace(SelectedVolumeUrl));

            // Auto-load volumes on creation (authenticated or anonymous; anonymous uses unauthenticated API)
            _ = LoadVolumesAsync();
            if (_bearerToken == null)
            {
                ShowManualEntry = true; // Auto-expand manual entry for anonymous users as fallback
            }
        }

        public ObservableCollection<VolumeTreeNode> OrganizationNodes { get; }
        public ObservableCollection<VolumeInfo> RecentVolumes { get; }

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

        public VolumeTreeNode SelectedVolume
        {
            get => _selectedVolume;
            set
            {
                if (_selectedVolume != value)
                {
                    _selectedVolume = value;
                    // Tree/recent selection must win over a pre-filled default (Jotunn/Viking
                    // InitialVolumeUrl). Same pattern as SegmentationServiceSelectionViewModel.
                    if (!string.IsNullOrWhiteSpace(_manualVolumeUrl) && value?.Volume != null)
                        ManualVolumeUrl = string.Empty;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(SelectedVolumeUrl));
                    OnPropertyChanged(nameof(SelectedVolumeDescription));
                    (SelectCommand as RelayCommand)?.RaiseCanExecuteChanged();
                    (CopyUrlCommand as RelayCommand)?.RaiseCanExecuteChanged();
                }
            }
        }

        public string SelectedVolumeDescription
        {
            get
            {
                if (SelectedVolume?.Volume != null)
                {
                    return SelectedVolume.Volume.Description ?? string.Empty;
                }
                return string.Empty;
            }
        }

        public string SelectedVolumeUrl
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(ManualVolumeUrl))
                    return AppendDefaultVolumeFilenameIfMissing(ManualVolumeUrl);

                if (SelectedVolume?.Volume != null)
                    return SelectedVolume.Volume.VolumeXmlUrl;

                return string.Empty;
            }
        }

        public string ManualVolumeUrl
        {
            get => _manualVolumeUrl;
            set
            {
                if (_manualVolumeUrl != value)
                {
                    _manualVolumeUrl = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(SelectedVolumeUrl));
                    (SelectCommand as RelayCommand)?.RaiseCanExecuteChanged();
                    (CopyUrlCommand as RelayCommand)?.RaiseCanExecuteChanged();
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
        public ICommand CancelCommand { get; }
        public ICommand LoadVolumesCommand { get; }
        public ICommand CopyUrlCommand { get; }

        private bool CanSelect => !IsLoading &&
            (SelectedVolume?.Volume != null || !string.IsNullOrWhiteSpace(ManualVolumeUrl));

        public event EventHandler<VolumeSelectedEventArgs> VolumeSelected;
        public event EventHandler SelectionCancelled;
        public event PropertyChangedEventHandler PropertyChanged;


        public void AddRecentVolume(string url, string name)
        {
            if (string.IsNullOrWhiteSpace(url))
                return;

            // Remove any existing entry with the same URL to avoid duplicates
            var existingEntry = RecentVolumes.FirstOrDefault(v =>
                string.Equals(v.VolumeXmlUrl, url, StringComparison.OrdinalIgnoreCase));

            if (existingEntry != null)
            {
                RecentVolumes.Remove(existingEntry);
            }

            VolumeInfo volumeInfo = new()
            {
                VolumeXmlUrl = url,
                Name = name ?? ExtractVolumeName(url),
                Organization = "Recent"
            };

            // Insert at the top of the list (most recent)
            RecentVolumes.Insert(0, volumeInfo);
        }

        public void SelectMostRecentVolumeIfAvailable()
        {
            if (RecentVolumes.Count > 0)
            {
                var mostRecentVolume = RecentVolumes[0];
                VolumeTreeNode node = new()
                {
                    Volume = mostRecentVolume,
                    Name = mostRecentVolume.Name,
                    IsOrganization = false
                };
                SelectedVolume = node;
            }
        }

        /// <summary>
        /// Selects a volume from the Identity tree or recent list by resource name (e.g. RC1).
        /// Used when a launch code carries volumeName but not a usable endpoint URL yet.
        /// </summary>
        public bool TrySelectVolumeByName(string volumeName)
        {
            if (string.IsNullOrWhiteSpace(volumeName))
                return false;

            VolumeInfo recent = RecentVolumes.FirstOrDefault(v =>
                string.Equals(v.Name, volumeName, StringComparison.OrdinalIgnoreCase));
            if (recent != null)
            {
                SelectedVolume = new VolumeTreeNode
                {
                    Volume = recent,
                    Name = recent.Name,
                    IsOrganization = false
                };
                return true;
            }

            VolumeTreeNode match = FindVolumeNodeByName(OrganizationNodes, volumeName);
            if (match == null)
                return false;

            SelectedVolume = match;
            return true;
        }

        /// <summary>
        /// Finds the volume Identity listed for <paramref name="url"/>, so a selection made from the recent list,
        /// a launch code or manual entry still carries the correction service and annotation database Identity
        /// assigned. Recent entries hold only a URL and a name, so without this lookup they lose both.
        /// </summary>
        /// <param name="url">Volume URL being opened; matched ignoring case and a missing default file name.</param>
        /// <param name="name">Volume name from the selection, used when no URL matches; may be null.</param>
        /// <returns>The Identity tree entry, or null when the tree is not loaded or has no match. UI thread only.</returns>
        private VolumeInfo FindIdentityTreeVolume(string url, string name)
        {
            string wanted = AppendDefaultVolumeFilenameIfMissing(url);
            VolumeInfo byName = null;
            foreach (VolumeInfo candidate in EnumerateTreeVolumes(OrganizationNodes))
            {
                if (candidate.VolumeXmlUrl != null
                    && string.Equals(AppendDefaultVolumeFilenameIfMissing(candidate.VolumeXmlUrl), wanted, StringComparison.OrdinalIgnoreCase))
                {
                    return candidate;
                }

                if (byName is null && !string.IsNullOrWhiteSpace(name)
                    && string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    byName = candidate;
                }
            }

            return byName;
        }

        private static IEnumerable<VolumeInfo> EnumerateTreeVolumes(IEnumerable<VolumeTreeNode> nodes)
        {
            foreach (VolumeTreeNode node in nodes ?? [])
            {
                if (node?.Volume != null)
                    yield return node.Volume;

                if (node?.Children != null)
                {
                    foreach (VolumeInfo child in EnumerateTreeVolumes(node.Children))
                        yield return child;
                }
            }
        }

        private static VolumeTreeNode FindVolumeNodeByName(IEnumerable<VolumeTreeNode> nodes, string volumeName)
        {
            foreach (VolumeTreeNode node in nodes)
            {
                if (node == null)
                    continue;
                if (node.Volume != null
                    && string.Equals(node.Volume.Name, volumeName, StringComparison.OrdinalIgnoreCase))
                {
                    return node;
                }

                if (node.Children != null)
                {
                    VolumeTreeNode child = FindVolumeNodeByName(node.Children, volumeName);
                    if (child != null)
                        return child;
                }
            }

            return null;
        }

        private string ExtractVolumeName(string url)
        {
            try
            {
                Uri uri = new(url);
                var segments = uri.Segments;
                if (segments.Length > 1)
                {
                    var lastSegment = segments[segments.Length - 1].TrimEnd('/');

                    // Drop the extension: the rightmost '.' and everything after it. A name with no '.', or only a
                    // leading one, is kept whole.
                    int extensionStart = lastSegment.LastIndexOf('.');
                    return extensionStart > 0 ? lastSegment.Substring(0, extensionStart) : lastSegment;
                }
                return uri.Host;
            }
            catch
            {
                return url;
            }
        }

        private async Task LoadVolumesAsync()
        {
            IsLoading = true;
            StatusMessage = "Loading volumes...";

            try
            {
                if (!Uri.TryCreate(_identityServerUrl, UriKind.Absolute, out Uri identityUri))
                {
                    StatusMessage = "Invalid Identity Server URL";
                    return;
                }

                var identityApiUri = IdentityEndpoints.FromIdentityServer(identityUri);

                // Debug logging
                Trace.WriteLine($"[VolumeSelection] Identity Server URL: {identityUri}");
                Trace.WriteLine($"[VolumeSelection] Identity API URL: {identityApiUri}");
                Trace.WriteLine($"[VolumeSelection] Full endpoint will be: {new Uri(identityApiUri, "Permissions/UserAccessibleVolumeTree")}");

                IdentityApiHelper helper = new()
                {
                    IdentityApiURL = identityApiUri
                };

                // Pass null for anonymous (unauthenticated GET returns Anonymous-accessible volumes)
                var apiTreeNodes = await helper.RetrieveUserAccessibleVolumeTree(_bearerToken);

                if (apiTreeNodes is null || apiTreeNodes.Count == 0)
                {
                    StatusMessage = "No volumes available from server. Use manual entry or recent volumes.";
                    return;
                }

                OrganizationNodes.Clear();

                int totalVolumes = 0;
                foreach (var apiNode in apiTreeNodes)
                {
                    try
                    {
                        var uiNode = BuildUITreeNodeFromApiNode(apiNode);
                        if (uiNode != null)
                        {
                            OrganizationNodes.Add(uiNode);
                            totalVolumes += CountVolumesInNode(uiNode);
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Trace.WriteLine($"Error processing tree node {apiNode?.Name}: {ex.Message}");
                    }
                }

                StatusMessage = $"Loaded {totalVolumes} volume(s)";
            }
            catch (System.Net.Http.HttpRequestException httpEx) when (httpEx.Message.Contains("404"))
            {
                // The volumes API endpoint doesn't exist on this Identity Server
                // This is expected for servers that don't implement the UserAccessibleVolumeTree endpoint
                StatusMessage = "Volume list unavailable. Please use manual entry or recent volumes.";
                System.Diagnostics.Trace.WriteLine($"VolumeTree API not available (404): {httpEx.Message}");
                ShowManualEntry = true; // Auto-expand manual entry section
            }
            catch (Exception ex)
            {
                StatusMessage = $"Cannot load volumes from server. Use manual entry or recent volumes.";
                System.Diagnostics.Trace.WriteLine($"Error loading volumes: {ex}");
                ShowManualEntry = true; // Auto-expand manual entry section
            }
            finally
            {
                IsLoading = false;
            }
        }

        private VolumeTreeNode BuildUITreeNodeFromApiNode(Viking.Tokens.ApiVolumeTreeNode apiNode)
        {
            if (apiNode is null)
                return null;

            VolumeTreeNode uiNode = new()
            {
                Name = apiNode.Name ?? "Unnamed",
                IsOrganization = true,
                Children = []
            };

            // Process Volumes (the leaves)
            if (apiNode.Volumes != null)
            {
                foreach (var volumePermission in apiNode.Volumes)
                {
                    try
                    {
                        var volumeInfo = ConvertUserResourcePermissionsToVolumeInfo(volumePermission);
                        VolumeTreeNode volumeNode = new()
                        {
                            Name = volumeInfo.Name,
                            Volume = volumeInfo,
                            IsOrganization = false
                        };
                        uiNode.Children.Add(volumeNode);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Trace.WriteLine($"Error processing volume {volumePermission?.Id}: {ex.Message}");
                    }
                }
            }

            // Recursively process Children
            if (apiNode.Children != null)
            {
                foreach (var childApiNode in apiNode.Children)
                {
                    try
                    {
                        var childUiNode = BuildUITreeNodeFromApiNode(childApiNode);
                        if (childUiNode != null)
                        {
                            uiNode.Children.Add(childUiNode);
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Trace.WriteLine($"Error processing child node {childApiNode?.Name}: {ex.Message}");
                    }
                }
            }

            return uiNode;
        }

        private VolumeInfo ConvertUserResourcePermissionsToVolumeInfo(Viking.Tokens.UserResourcePermissions resourcePermissions)
        {
            VolumeInfo volumeInfo = new()
            {
                Id = resourcePermissions.Id,
                Name = resourcePermissions.Name ?? $"Volume {resourcePermissions.Id}"
            };

            if (resourcePermissions.Metadata != null)
            {
                volumeInfo.VolumeXmlUrl = TryGetMetadataString(resourcePermissions.Metadata, "Endpoint");
                volumeInfo.Description = TryGetMetadataString(resourcePermissions.Metadata, "Description");
                // Present only when Identity assigned a correction service to the context.
                volumeInfo.CorrectionServiceUrl = TryGetMetadataString(resourcePermissions.Metadata, "CorrectionServiceUrl");
                volumeInfo.AnnotationDatabaseName = TryGetMetadataString(resourcePermissions.Metadata, "AnnotationDatabaseName");
                volumeInfo.ODataEndpoint = TryGetMetadataString(resourcePermissions.Metadata, "ODataEndpoint");
            }

            System.Diagnostics.Trace.WriteLine($"[VolumeSelection] Converted VolumeInfo: Id={volumeInfo.Id}, Name={volumeInfo.Name}, VolumeXmlUrl={volumeInfo.VolumeXmlUrl ?? "(null)"}, Description={volumeInfo.Description ?? "(null)"}, CorrectionServiceUrl={volumeInfo.CorrectionServiceUrl ?? "(null)"}, AnnotationDatabaseName={volumeInfo.AnnotationDatabaseName ?? "(null)"}");

            return volumeInfo;
        }

        private int CountVolumesInNode(VolumeTreeNode node)
        {
            if (node is null)
                return 0;

            int count = 0;
            if (node.Volume != null && !node.IsOrganization)
            {
                count = 1;
            }

            if (node.Children != null)
            {
                foreach (var child in node.Children)
                {
                    count += CountVolumesInNode(child);
                }
            }

            return count;
        }

        private void SelectVolume()
        {
            string selectedUrl = null;
            string selectedName = null;
            string correctionServiceUrl = null;
            string annotationDatabaseName = null;

            if (!string.IsNullOrWhiteSpace(ManualVolumeUrl))
            {
                selectedUrl = ManualVolumeUrl;
                selectedName = null;
                System.Diagnostics.Trace.WriteLine($"[VolumeSelection] Using manually entered volume: {selectedUrl}");
            }
            else if (SelectedVolume?.Volume != null)
            {
                selectedUrl = SelectedVolume.Volume.VolumeXmlUrl;
                selectedName = SelectedVolume.Volume.Name;
                correctionServiceUrl = SelectedVolume.Volume.CorrectionServiceUrl;
                annotationDatabaseName = SelectedVolume.Volume.AnnotationDatabaseName;
                System.Diagnostics.Trace.WriteLine($"[VolumeSelection] SelectedVolume.Volume exists - VolumeXmlUrl={selectedUrl ?? "(null)"}, Name={selectedName ?? "(null)"}");
            }
            else
            {
                System.Diagnostics.Trace.WriteLine($"[VolumeSelection] No volume selected (SelectedVolume={SelectedVolume}, Volume={SelectedVolume?.Volume})");
            }

            if (!string.IsNullOrWhiteSpace(selectedUrl) && string.IsNullOrWhiteSpace(correctionServiceUrl))
            {
                VolumeInfo treeVolume = FindIdentityTreeVolume(selectedUrl, selectedName);
                if (treeVolume != null)
                {
                    correctionServiceUrl = treeVolume.CorrectionServiceUrl;
                    annotationDatabaseName = treeVolume.AnnotationDatabaseName;
                    System.Diagnostics.Trace.WriteLine($"[VolumeSelection] Selection had no correction service; took it from Identity volume '{treeVolume.Name}': CorrectionServiceUrl={correctionServiceUrl ?? "(null)"}, AnnotationDatabaseName={annotationDatabaseName ?? "(null)"}");
                }
            }

            if (!string.IsNullOrWhiteSpace(selectedUrl))
            {
                // Ensure URL has proper format (add volume.vikingxml if needed)
                selectedUrl = AppendDefaultVolumeFilenameIfMissing(selectedUrl);

                System.Diagnostics.Trace.WriteLine($"[VolumeSelection] Final volume URL: {selectedUrl}, Name: {selectedName ?? "(null - will load from XML)"}, CorrectionServiceUrl: {correctionServiceUrl ?? "(null)"}, AnnotationDatabaseName: {annotationDatabaseName ?? "(null)"}");
                VolumeSelected?.Invoke(this, new VolumeSelectedEventArgs
                {
                    Url = selectedUrl,
                    Name = selectedName,
                    CorrectionServiceUrl = correctionServiceUrl,
                    AnnotationDatabaseName = annotationDatabaseName
                });
            }
            else
            {
                System.Diagnostics.Trace.WriteLine($"[VolumeSelection] ERROR: selectedUrl is null or empty, cannot raise VolumeSelected event");
                StatusMessage = "Error: Volume URL is not available. Please enter URL manually.";
                MessageBox.Show(
                    "This volume has no VikingXML URL. Select a different volume or enter a volume.vikingxml URL under Advanced.",
                    "Select Volume",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private void Cancel() => SelectionCancelled?.Invoke(this, EventArgs.Empty);

        private void CopyUrlToClipboard()
        {
            if (!string.IsNullOrWhiteSpace(SelectedVolumeUrl))
            {
                try
                {
                    System.Windows.Clipboard.SetText(SelectedVolumeUrl);
                    StatusMessage = "Volume URL copied to clipboard";
                }
                catch (Exception ex)
                {
                    StatusMessage = $"Failed to copy URL: {ex.Message}";
                    System.Diagnostics.Trace.WriteLine($"Error copying to clipboard: {ex}");
                }
            }
        }

        private string AppendDefaultVolumeFilenameIfMissing(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return url;

            try
            {
                Uri websiteUri = new(url);
                string path = websiteUri.GetComponents(UriComponents.Path, UriFormat.SafeUnescaped);
                // Only the last segment names a file: a dot in a folder (/RC1.v2/) does not.
                if (!path.Substring(path.LastIndexOf('/') + 1).Contains('.'))
                {
                    if (!url.EndsWith("/"))
                        url += "/";

                    url += "volume.vikingxml";
                }
            }
            catch (UriFormatException)
            {
                // If URL is invalid, return as-is
                return url;
            }

            return url;
        }

        /// <summary>
        /// Reads a metadata value from Identity volume-tree JSON. System.Text.Json stores
        /// Dictionary&lt;string, object&gt; values as JsonElement, and ASP.NET may camelCase keys.
        /// </summary>
        internal static string TryGetMetadataString(IDictionary<string, object> metadata, string key)
        {
            if (metadata == null || string.IsNullOrEmpty(key))
                return null;

            if (!metadata.TryGetValue(key, out object value))
            {
                value = null;
                foreach (var pair in metadata)
                {
                    if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
                    {
                        value = pair.Value;
                        break;
                    }
                }
            }

            return UnwrapMetadataValue(value);
        }

        static string UnwrapMetadataValue(object value)
        {
            if (value is null)
                return null;
            if (value is string text)
                return string.IsNullOrWhiteSpace(text) ? null : text;
            if (value is JsonElement element)
            {
                return element.ValueKind switch
                {
                    JsonValueKind.String => element.GetString(),
                    JsonValueKind.Null or JsonValueKind.Undefined => null,
                    _ => element.ToString()
                };
            }

            return value.ToString();
        }

        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public class VolumeTreeNode : INotifyPropertyChanged
    {
        private string _name;
        private bool _isOrganization;
        private VolumeInfo _volume;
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

        public bool IsOrganization
        {
            get => _isOrganization;
            set
            {
                if (_isOrganization != value)
                {
                    _isOrganization = value;
                    OnPropertyChanged();
                }
            }
        }

        public VolumeInfo Volume
        {
            get => _volume;
            set
            {
                if (_volume != value)
                {
                    _volume = value;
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

        public ObservableCollection<VolumeTreeNode> Children { get; set; }

        public event PropertyChangedEventHandler PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    }

    public class VolumeSelectedEventArgs : EventArgs
    {
        public string Url { get; set; }

        public string Name { get; set; }

        /// <summary>Correction service URL Identity sent for the chosen context; null for manual entry or no service.</summary>
        public string CorrectionServiceUrl { get; set; }

        /// <summary>Annotation database of the chosen context, used with the StosGroup to key corrections.</summary>
        public string AnnotationDatabaseName { get; set; }
    }
}

