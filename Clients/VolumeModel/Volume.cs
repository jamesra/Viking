using Geometry;
using Geometry.Transforms;
//using System.IO.Compression;
using System.IO.Compression;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using UnitsAndScale;
using Utils;
using VolumeModel;
using Viking.Common;

namespace Viking.VolumeModel
{
    public class OCPChannelInfo
    {
        public string Name;
        public string Path;

        public OCPChannelInfo(string Name, string Path)
        {
            this.Name = Name;
            this.Path = Path;
        }

        public OCPChannelInfo(XElement elem)
        {
            this.Name = elem.GetAttributeCaseInsensitive("name").Value;
            this.Path = elem.HasAttributeCaseInsensitive("path") ? elem.GetAttributeCaseInsensitive("path").Value : this.Name;
        }
    }

    public class EndpointInformation(string Authentication, string Endpoint, string exportURL)
    {
        public readonly Uri AuthenticationURL = new(Authentication);
        public readonly Uri EndpointURL = new(Endpoint);
        public readonly Uri ExportURL = exportURL is null ? null : new Uri(exportURL);

        internal static EndpointInformation CreateFromElement(XElement elem)
        {
            return new EndpointInformation(elem.GetAttributeCaseInsensitive("authentication").Value,
                                           elem.GetAttributeCaseInsensitive("endpoint").Value,
                                           elem.GetAttributeCaseInsensitive("exporturl")?.Value);
        }
    }

    public class TileServerInfo
    {
        public string Host { get; private set; }
        public string CoordSpaceName { get; private set; }
        public int TileXDim { get; private set; }
        public int TileYDim { get; private set; }
        public int GridXDim { get; private set; }
        public int GridYDim { get; private set; }
        public int MaxLevel { get; private set; }
        public string FilePrefix { get; private set; }
        public string FilePostfix { get; private set; }

        public List<OCPChannelInfo> Channels { get; private set; }

        public static TileServerInfo CreateFromElement(XElement node)
        {
            TileServerInfo info = new()
            {
                TileXDim = System.Convert.ToInt32(node.GetAttributeCaseInsensitive("TileXDim").Value),
                TileYDim = System.Convert.ToInt32(node.GetAttributeCaseInsensitive("TileYDim").Value),
                GridXDim = System.Convert.ToInt32(node.GetAttributeCaseInsensitive("GridXDim").Value),
                GridYDim = System.Convert.ToInt32(node.GetAttributeCaseInsensitive("GridYDim").Value),
                MaxLevel = System.Convert.ToInt32(node.GetAttributeCaseInsensitive("MaxLevel").Value),
                FilePrefix = node.GetAttributeCaseInsensitive("FilePrefix").Value,
                FilePostfix = node.GetAttributeCaseInsensitive("FilePostfix").Value,
                Host = node.GetAttributeCaseInsensitive("host").Value,
                CoordSpaceName = node.GetAttributeCaseInsensitive("coordspacename").Value,

                Channels = [.. node.Elements().Where(e => e.Name == "Channel").Select(e => new OCPChannelInfo(e))]
            };
            return info;
        }

        protected TileServerInfo()
        {

        }
    }



    /// <summary>
    /// Collection of volumes, sections and tiles. There is only one dataset loaded at a time.
    /// TODO: Split parsing the VikingXML into a separate class
    /// </summary>
    public class Volume
    {
        /// <summary>
        /// Friendly name for the volume
        /// </summary>
        public string Name = "";

        /// <summary>
        /// Name of the volume transform to use by default
        /// </summary>
        public string DefaultVolumeTransform = null;

        /// <summary>
        /// Name of the default stos group
        /// </summary>
        public string DefaultStosGroup = null;

        /// <summary>
        /// Name of the default image pyramid
        /// </summary>
        public string DefaultImagePyramid = null;

        /// <summary>
        /// Name of the default tile-to-mosaic transform when using pyramids
        /// </summary>
        public string DefaultMosaicTransform = null;

        /// <summary>
        /// The starting section number read from meta-data
        /// </summary>
        public int? DefaultSectionNumber = new int?();

        /// <summary>
        /// If true the VikingXML requests the client update the server volume positions if they are noticeably different.
        /// </summary>
        public bool UpdateServerVolumePositions = false;

        public EndpointInformation Endpoint = null;

        private string _UniqueID = "";
        /// <summary>
        /// Unique ID for this volume on the server
        /// </summary>
        public string UniqueID => _UniqueID;

        /// <summary>
        /// Set to true if the volume is located on the local drive
        /// False if over a network
        /// </summary>
        private readonly bool _IsLocal;
        public bool IsLocal => _IsLocal;

        /// <summary>
        /// Credentials to use during web requests
        /// </summary>
        public System.Net.NetworkCredential UserCredentials = new("anonymous", "connectome");

        private readonly XElement _VolumeElement;

        /// <summary>
        /// The XML document used to initialize the volume.  Contains all configuration settings from the server.
        /// </summary>
        public XElement VolumeElement => _VolumeElement;

        /// <summary>
        /// Names of transform groups that can be used to register images into the volume
        /// </summary>
        public List<string> VolumeTransformNames = ["None"];

        private readonly Dictionary<int, int> SectionToReferenceSectionBelow = [];

        /// <summary>
        /// Specified during loading, if the <DefaultTileset> element exists we assign all sections containing that tileset to use it as the default transform
        /// </summary>
        private string DefaultTileset = null;

        /// <summary>
        /// The server the volume transforms and image data is located on
        /// </summary>
        private string _Host;
        public string Host => _Host;


        /// <summary>
        /// The path we use to cache data on the local drive
        /// </summary>
        internal readonly VolumePaths Paths;

        /// <summary>
        /// The local directory where volume-specific data is cached
        /// </summary>
        public string LocalVolumeDir => Paths?.LocalVolumeDir;

        /// <summary>
        /// Maps a section number to its section object
        /// </summary>
        public SortedList<int, Section> Sections = [];

        private long _Initialized = 0;
        /// <summary>
        /// Set to true if the Initialize() method has previously completed for this instance
        /// </summary>
        public bool IsInitialized => Interlocked.Read(ref _Initialized) > 0;

        /// <summary>
        /// Sorted list containing the transforms for each volume transform we find
        /// Key = Downsample level
        /// Value = Dictionary mapping each section number to a stos transform.  This is because section numbers may not be continuos
        /// </summary>
        public SortedList<string, SortedList<int, ITransform>> Transforms = [];

        public int NumSections => Sections.Count;

        private IAxisUnits _DefaultXYScale;

        public IAxisUnits DefaultXYScale => _DefaultXYScale;

        /// <summary>
        /// This task is set to completed when the volume is initialized.
        /// </summary>
        public Task InitializationTask { get; private set; }

        /// <summary>
        /// Returns the section that the passed section was registered to
        /// </summary>
        /// <param name="?"></param>
        /// <returns></returns>
        public Section GetReferenceSectionBelow(Section section)
        {
            if (section is null)
                return null;

            //Optimistic implementation that looks at section immediately above
            int refnumber = section.Number - 1;
            int minSectionNumber = Sections.Keys.Min();
            while (refnumber >= minSectionNumber)
            {
                if (Sections.TryGetValue(refnumber, out var below))
                    return below;
                refnumber--;
            }

            return null;
        }

        /// <summary>
        /// Returns the section that the passed section was registered to
        /// </summary>
        /// <param name="?"></param>
        /// <returns></returns>
        public Section GetReferenceSectionAbove(Section section)
        {
            if (section is null)
                return null;

            //Optimistic implementation that looks at section immediately above
            int refnumber = section.Number + 1;
            int maxSectionNumber = Sections.Keys.Max();
            while (refnumber <= maxSectionNumber)
            {
                if (Sections.TryGetValue(refnumber, out var above))
                    return above;
                refnumber++;
            }

            return null;
        }

        private readonly List<TileServerInfo> TileServerList = [];

        /// <summary>
        /// Tile pixel width from the first tile server, or null if no tile servers are configured.
        /// Used to compute the max concurrent texture request limit.
        /// </summary>
        public int? DefaultTileWidth => TileServerList.Count > 0 ? TileServerList[0].TileXDim : null;

        private XDocument VolumeXML;

        /// <summary>
        /// Loads the .xml file describing the volume and populates the name, number of sections, and other top-level information.
        /// Does not load details for each section or each transform until Volume.Initialize() is called.
        /// </summary>
        /// <param name="path"></param>
        /// <param name="localCachePath"></param>
        /// <param name="workerThread"></param>
        /// <param name="token"></param>
        /// <returns></returns>
        /// <exception cref="ArgumentNullException"></exception>
        /// <exception cref="TaskCanceledException"></exception>
        public static async Task<Volume> CreateAsync(string path, string localCachePath, IProgress<ProgressInfo> workerThread, CancellationToken token)
        {
            if (path is null)
                throw new ArgumentNullException(nameof(path));

            var document = await LoadXDocumentAsync(path, token, null, workerThread).ConfigureAwait(false);
            Volume output = new(path, localCachePath, document);

            if (token.IsCancellationRequested)
                throw new TaskCanceledException();

            return output;
        }

        internal Volume(string path, string localCachePath, XDocument VolumeXML)
        {
            DefaultChannels = [];

            if (IsVolumePathLocal(path))
            {
                //This code remains, but the value is replaced if a value is found in the XML file
                this._Host = RemoveXMLExtension(path);
                this._IsLocal = true;
            }

            this._Host = path;
            this._VolumeElement = GetVolumeElement(VolumeXML);
            LoadDefaultsFromVolumeElement(_VolumeElement);
            LoadDefaultsFromXML(_VolumeElement);
            this.Paths = new VolumePaths(localCachePath, this.Name);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="path">The host and path to the volume, no filenames</param>
        /// <param name="localCachePath">LocaL cache path corresponding to the path</param>
        /// <param name="workerThread">optional worker thread to report progress</param>
        public Volume(string path, string localCachePath, XDocument VolumeXML, IProgress<ProgressInfo> workerThread)
        {
            //Load the default settings from user preferences
            //ChannelInfo DefaultChannel = new ChannelInfo();
            DefaultChannels = [];

            this._Host = path;
            this._VolumeElement = GetVolumeElement(VolumeXML);
            LoadDefaultsFromVolumeElement(_VolumeElement);
            LoadDefaultsFromXML(_VolumeElement);

            this.Paths = new VolumePaths(localCachePath, this.Name);

            //Initialize(workerThread);
        }


        #region Channels

        private ChannelInfo[] _DefaultChannels = [];

        public ChannelInfo[] DefaultChannels
        {
            get => _DefaultChannels;
            set
            {
                if (null == value)
                {
                    _DefaultChannels = [];
                    return;
                }

                _DefaultChannels = value;
            }
        }

        //A list of all channel names found in the volume
        //TODO: Modify to a per section basis?
        private static readonly List<string> _ChannelNames = [];

        /// <summary>
        /// Held for every read and write of <see cref="_ChannelNames"/>. The list is static, so every
        /// <see cref="Volume"/> in the process shares it: a volume's load writes it from the thread that runs the load
        /// (a thread-pool thread in Viking) and the channel setup UI reads it from the UI thread. Nothing is called
        /// while it is held, so it cannot deadlock.
        /// </summary>
        private static readonly object _channelNamesLock = new();

        /// <summary>
        /// A sorted, thread-safe snapshot of all channel names found on sections in the volume.
        /// </summary>
        public static string[] ChannelNames
        {
            get
            {
                lock (_channelNamesLock)
                    return [.. _ChannelNames];
            }
        }

        /// <summary>
        /// Adds a channel name if not already present, keeping the list sorted. Thread-safe and idempotent.
        /// </summary>
        private static void AddChannel(string name)
        {
            lock (_channelNamesLock)
            {
                if (false == _ChannelNames.Contains(name))
                {
                    _ChannelNames.Add(name);
                    _ChannelNames.Sort();
                }
            }
        }

        /// <summary>
        /// Removes a channel name if present. Thread-safe.
        /// </summary>
        public static void RemoveChannel(string name)
        {
            lock (_channelNamesLock)
            {
                _ChannelNames.Remove(name);
            }
        }

        #endregion

        public static bool IsVolumePathLocal(string path)
        {
            Uri uri = new(path);
            if (uri.Scheme == "http" || uri.Scheme == "https")
                return false;

            return true;
        }

        /*
        /// <summary>
        /// Loads a path, determines whether path refers to XML file or a local directory
        /// </summary>
        /// <param name="path"></param>
        public static XDocument LoadXDocument(string path, System.Net.NetworkCredential UserCredentials = null, Viking.Common.IProgressReporter workerThread = null)
        {
            if (path is null)
                throw new ArgumentNullException(nameof(path));
            Uri uri = new Uri(path);

            workerThread?.Report(0, $"Requesting {path}");

            XDocument XMLInitData;
            if (uri.Scheme == "http" || uri.Scheme == "https")
                XMLInitData = LoadHttp(path, UserCredentials);
            else
                XMLInitData = LoadLocal(uri.LocalPath);

            return XMLInitData;
        }
        */

        /// <summary>
        /// Last successful HTTP VikingXML body, keyed by the URL string the caller passed.
        /// The login window loads the file for Identity; the splash <see cref="CreateAsync"/> reuses it
        /// instead of downloading several megabytes again. One entry only — a new URL replaces it.
        /// </summary>
        private static readonly object HttpXmlCacheGate = new();
        private static string HttpXmlCacheUrl;
        private static string HttpXmlCacheText;
        private static string HttpXmlInflightUrl;
        private static Task<string> HttpXmlInflight;

        /// <summary>
        /// Loads a path, determines whether path refers to XML file or a local directory
        /// </summary>
        /// <param name="path"></param>
        public static Task<XDocument> LoadXDocumentAsync(string path, CancellationToken token, System.Net.NetworkCredential UserCredentials = null, IProgress<ProgressInfo> workerThread = null)
        {
            if (path is null)
                throw new ArgumentNullException(nameof(path));
            Uri uri = new(path);

            workerThread?.Report(new ProgressInfo($"Requesting {path}", 0, 100));

            if (uri.Scheme == "http" || uri.Scheme == "https")
                return LoadHTTPAsync(path, UserCredentials, token);
            else
                return LoadLocalAsync(uri.LocalPath, token);
        }

        /// <summary>
        /// Starts downloading an HTTP(S) VikingXML in the background so a later
        /// <see cref="LoadXDocumentAsync"/> (login parse or splash <see cref="CreateAsync"/>) can reuse the body.
        /// No-op for non-HTTP paths. Safe to call more than once for the same URL.
        /// </summary>
        /// <param name="path">Volume description URL.</param>
        /// <param name="userCredentials">Optional credentials for HTTPS; same as <see cref="LoadXDocumentAsync"/>.</param>
        public static void PrefetchHttpXml(string path, System.Net.NetworkCredential userCredentials = null)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;

            Uri uri;
            try
            {
                uri = new Uri(path);
            }
            catch (UriFormatException)
            {
                return;
            }

            if (uri.Scheme != "http" && uri.Scheme != "https")
                return;

            // Fire and forget: GetHttpXmlTextAsync dedupes in-flight and fills the cache.
            _ = GetHttpXmlTextAsync(path, userCredentials, CancellationToken.None);
        }

        /// <summary>True when <paramref name="path"/> names a VikingXML or XML file rather than a folder.</summary>
        internal static bool IsVolumeDescriptionFile(string path)
        {
            string trimmed = path.Split('?', '#')[0];
            return trimmed.EndsWith(".VikingXML", StringComparison.OrdinalIgnoreCase) || trimmed.EndsWith(".xml", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Test helper: clears the HTTP VikingXML reuse cache.</summary>
        internal static void ClearHttpXmlCacheForTests()
        {
            lock (HttpXmlCacheGate)
            {
                HttpXmlCacheUrl = null;
                HttpXmlCacheText = null;
                HttpXmlInflightUrl = null;
                HttpXmlInflight = null;
            }
        }

        /// <summary>Test helper: seeds the HTTP VikingXML reuse cache without a network call.</summary>
        internal static void SeedHttpXmlCacheForTests(string path, string xmlText)
        {
            if (path is null)
                throw new ArgumentNullException(nameof(path));
            if (xmlText is null)
                throw new ArgumentNullException(nameof(xmlText));

            lock (HttpXmlCacheGate)
            {
                HttpXmlCacheUrl = path;
                HttpXmlCacheText = xmlText;
                HttpXmlInflightUrl = null;
                HttpXmlInflight = null;
            }
        }

        static string RemoveXMLExtension(string path)
        {
            //Remove the .xml file from the path
            int iRemove = path.LastIndexOf('/');
            string VolumePath = path;
            if (iRemove > 0)
            {
                VolumePath = VolumePath.Remove(iRemove);
            }

            return VolumePath;
        }

        protected static async Task<XDocument> LoadHTTPAsync(string path, System.Net.NetworkCredential UserCredentials, CancellationToken token)
        {
            string content = await GetHttpXmlTextAsync(path, UserCredentials, token).ConfigureAwait(false);
            return XDocument.Parse(content);
        }

        /// <summary>
        /// Returns the VikingXML body for <paramref name="path"/>, sharing one download across callers
        /// (login Identity parse and splash volume create) and remembering the last successful body.
        /// </summary>
        private static async Task<string> GetHttpXmlTextAsync(string path, System.Net.NetworkCredential userCredentials, CancellationToken token)
        {
            Task<string> download;
            lock (HttpXmlCacheGate)
            {
                if (HttpXmlCacheText != null
                    && string.Equals(HttpXmlCacheUrl, path, StringComparison.OrdinalIgnoreCase))
                {
                    return HttpXmlCacheText;
                }

                if (HttpXmlInflight != null
                    && string.Equals(HttpXmlInflightUrl, path, StringComparison.OrdinalIgnoreCase))
                {
                    download = HttpXmlInflight;
                }
                else
                {
                    download = DownloadHttpXmlTextAsync(path, userCredentials, token);
                    HttpXmlInflightUrl = path;
                    HttpXmlInflight = download;
                }
            }

            try
            {
                string content = await download.ConfigureAwait(false);
                lock (HttpXmlCacheGate)
                {
                    HttpXmlCacheUrl = path;
                    HttpXmlCacheText = content;
                    if (ReferenceEquals(HttpXmlInflight, download))
                    {
                        HttpXmlInflightUrl = null;
                        HttpXmlInflight = null;
                    }
                }

                return content;
            }
            catch
            {
                lock (HttpXmlCacheGate)
                {
                    if (ReferenceEquals(HttpXmlInflight, download))
                    {
                        HttpXmlInflightUrl = null;
                        HttpXmlInflight = null;
                    }
                }

                throw;
            }
        }

        private const int VolumeXmlRequestTimeoutSeconds = 60;
        private const int VolumeXmlMaxRetries = 3;

        /// <summary>
        /// Linear retry backoff: retry n waits n times this. PROVISIONAL: no recorded source, like the retry count; the
        /// recovery time of failed volume XML loads would settle both.
        /// </summary>
        private const int VolumeXmlRetryBackoffMilliseconds = 1000;

        private static async Task<string> DownloadHttpXmlTextAsync(string path, System.Net.NetworkCredential userCredentials, CancellationToken token)
        {
            Uri pathURI = new(path);

            Exception lastException = null;
            for (int attempt = 0; attempt <= VolumeXmlMaxRetries; attempt++)
            {
                if (token.IsCancellationRequested)
                    throw new TaskCanceledException("LoadHttpAsync cancelled by token");

                if (attempt > 0)
                {
                    Trace.WriteLine($"Volume XML load retry {attempt}/{VolumeXmlMaxRetries} for {path}");
                    await Task.Delay(VolumeXmlRetryBackoffMilliseconds * attempt, token).ConfigureAwait(false);
                }

                // New handler per attempt: disposing HttpClient also disposes its handler by default.
                // AutomaticDecompression asks for gzip: a volume's VikingXML (RC1 2.1 MB) compresses about 10x,
                // which matters on slow links once the server compresses it; a plain answer reads as before.
                using HttpClientHandler handler = pathURI.Scheme.ToLower() == "https" && userCredentials != null
                    ? new HttpClientHandler
                    {
                        Credentials = userCredentials,
                        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
                    }
                    : new HttpClientHandler
                    {
                        UseDefaultCredentials = true,
                        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
                    };
                using HttpClient httpClient = new(handler);
                httpClient.Timeout = TimeSpan.FromSeconds(VolumeXmlRequestTimeoutSeconds);
                try
                {
                    var response = await httpClient.GetAsync(pathURI, token).ConfigureAwait(false);
                    response.EnsureSuccessStatusCode();

                    if (token.IsCancellationRequested)
                        throw new TaskCanceledException("LoadHttpAsync cancelled by token");

                    var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (token.IsCancellationRequested)
                        throw new TaskCanceledException("LoadHttpAsync cancelled by token");

                    return content;
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or ObjectDisposedException)
                {
                    lastException = e;
                    if (attempt == VolumeXmlMaxRetries)
                        throw new WebException($"Error connecting to volume server after {VolumeXmlMaxRetries + 1} attempts: \n{path}\n{e.Message}", e);
                }
            }

            if (lastException != null)
                throw new WebException($"Error connecting to volume server: \n{path}\n{lastException.Message}", lastException);
            throw new WebException($"Error connecting to volume server: \n{path}", null);
        }

        protected static XDocument LoadLocal(string path)
        {
            using FileStream f = File.OpenRead(path);
            using StreamReader XMLStreamReader = new(f);
            string text = XMLStreamReader.ReadToEnd();
            return XDocument.Parse(text);
        }


        protected static async Task<XDocument> LoadLocalAsync(string path, CancellationToken token)
        {
            using FileStream f = File.OpenRead(path);
            using StreamReader XMLStreamReader = new(f);
            string text = await XMLStreamReader.ReadToEndAsync().ConfigureAwait(false);
            if (token.IsCancellationRequested)
                throw new TaskCanceledException("LoadLocalAsync cancelled by token");
            return XDocument.Parse(text);
        }

        /// <summary>
        /// Writes a zip member to <paramref name="cachePath"/> when the cached file is missing or its content differs, and
        /// returns true if it wrote. The decision is by content (length, then bytes), never by the entry's time: a restored
        /// registration keeps an older time than the rebuilt file it replaces, and zip times carry no zone (Nornir's
        /// containers write UTC, .NET reads them as local), so time comparisons missed real changes.
        /// A written file is stamped with this machine's current UTC time, not the entry's. The transform's LastModified is
        /// the cached file's write time (TransformFactory.ParseStos), and derived caches (section-to-volume warps, composed
        /// transforms) are rebuilt when older than it, so every change of content invalidates them in every time zone.
        /// </summary>
        internal static bool UpdateCachedStosEntry(ZipArchiveEntry entry, string cachePath)
        {
            if (CachedFileMatches(entry, cachePath))
                return false;

            string directory = System.IO.Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(directory))
                System.IO.Directory.CreateDirectory(directory);

            string temp = cachePath + ".tmp";
            entry.ExtractToFile(temp, overwrite: true);
            if (System.IO.File.Exists(cachePath))
                System.IO.File.Delete(cachePath);
            System.IO.File.Move(temp, cachePath);
            System.IO.File.SetLastWriteTimeUtc(cachePath, DateTime.UtcNow);
            return true;
        }

        private static bool CachedFileMatches(ZipArchiveEntry entry, string cachePath)
        {
            FileInfo info = new(cachePath);
            if (!info.Exists || info.Length != entry.Length)
                return false;

            using Stream cached = info.OpenRead();
            using Stream member = entry.Open();
            byte[] a = new byte[81920], b = new byte[81920];
            while (true)
            {
                int readA = ReadFully(cached, a);
                int readB = ReadFully(member, b);
                if (readA != readB)
                    return false;
                if (readA == 0)
                    return true;
                for (int i = 0; i < readA; i++)
                {
                    if (a[i] != b[i])
                        return false;
                }
            }
        }

        private static int ReadFully(Stream stream, byte[] buffer)
        {
            int total = 0;
            while (total < buffer.Length)
            {
                int read = stream.Read(buffer, total, buffer.Length - total);
                if (read == 0)
                    break;
                total += read;
            }

            return total;
        }

        private static async Task<bool> FetchStosZip(Uri StosZipPath, System.Net.NetworkCredential UserCredentials, string LocalCachePath)
        {
            _ = UserCredentials;
            using HttpClient request = new()
            {
                BaseAddress = StosZipPath
            };

            try
            {
                using Stream responseStream = await request.GetStreamAsync(StosZipPath).ConfigureAwait(false);
                using ZipArchive archive = new(responseStream, ZipArchiveMode.Read);
                if (false == System.IO.Directory.Exists(LocalCachePath))
                    System.IO.Directory.CreateDirectory(LocalCachePath);

                string cacheRoot = System.IO.Path.GetFullPath(LocalCachePath);
                if (!cacheRoot.EndsWith(System.IO.Path.DirectorySeparatorChar.ToString()))
                    cacheRoot += System.IO.Path.DirectorySeparatorChar;

                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name))
                        continue;

                    if (entry.FullName.Contains(".."))
                        return false;

                    var expectedCachePath = System.IO.Path.GetFullPath(System.IO.Path.Combine(LocalCachePath, entry.FullName));
                    if (!expectedCachePath.StartsWith(cacheRoot, StringComparison.OrdinalIgnoreCase))
                        return false;

                    UpdateCachedStosEntry(entry, expectedCachePath);
                }
            }
            catch (WebException e)
            {
                Trace.WriteLine($"Error connecting to volume server: \n{StosZipPath}\n{e.Message}", "VolumeModel");
                return false;
            }
            catch (Exception)
            {
                Trace.WriteLine($"Could not open StosZip file: {StosZipPath}", "VolumeModel");
                return false;
            }

            return true;
        }

        /// <summary>
        /// We load any default values for the volume model first.  At the time I added this section
        /// loading threads referred to these values.  We don't want a race
        /// </summary>
        /// <param name="volumeElement"></param>
        private void LoadDefaultsFromXML(XElement volumeElement)
        {
            foreach (XNode node in volumeElement.Nodes().Where(n => n.NodeType == System.Xml.XmlNodeType.Element).ToList<XNode>())
            {
                if (node is not XElement elem)
                    continue;

                //Fetch the name if we know it
                switch (elem.Name.LocalName.ToLower())
                {
                    case "defaulttileset":
                        this.DefaultTileset = elem.GetAttributeCaseInsensitive("name").Value;
                        break;
                    case "channelinfo":
                        this.DefaultChannels = ChannelInfo.FromXML(elem);
                        break;
                    case "volumetoendpoint":
                        this.Endpoint = EndpointInformation.CreateFromElement(elem);
                        break;
                }
            }
        }

        private void LoadDefaultsFromVolumeElement(XElement volumeElement)
        {
            this.Name = volumeElement.GetAttributeCaseInsensitive("Name").Value;

            try
            {
                this.DefaultTileset = volumeElement.GetAttributeCaseInsensitive("defaulttileset").Value;
            }
            catch (XMLMissingDataException e) { Trace.WriteLine($"Optional {e}"); }

            try
            {
                this.DefaultImagePyramid = volumeElement.GetAttributeCaseInsensitive("defaultimagepyramid").Value;

            }
            catch (XMLMissingDataException e) { Trace.WriteLine($"Optional {e}"); }

            try
            {
                this.DefaultMosaicTransform = volumeElement.GetAttributeCaseInsensitive("defaultmosaictransform").Value;
            }
            catch (XMLMissingDataException e) { Trace.WriteLine($"Optional {e}"); }

            try
            {
                XAttribute defaultstosgroup = volumeElement.GetAttributeCaseInsensitive("defaultstosgroup");
                this.DefaultStosGroup = defaultstosgroup.Value;
            }
            catch (XMLMissingDataException e) { Trace.WriteLine($"Optional {e}"); }

            try
            {
                XAttribute updateVolumePositions = volumeElement.GetAttributeCaseInsensitive("updateservervolumepositions");
                this.UpdateServerVolumePositions = Convert.ToBoolean(updateVolumePositions.Value);
            }
            catch (XMLMissingDataException e) { Trace.WriteLine($"Optional {e}"); }

            try
            {
                XAttribute defaultsection = volumeElement.GetAttributeCaseInsensitive("defaultsection");
                if (defaultsection != null)
                {
                    try
                    {
                        this.DefaultSectionNumber = new int?(Convert.ToInt32(defaultsection.Value));
                    }
                    catch (FormatException)
                    {
                        Trace.WriteLine($"Unable to parse default section: {defaultsection.Value}");
                    }
                }
            }
            catch (XMLMissingDataException e) { Trace.WriteLine($"Optional {e}"); }

            // GetAttributeCaseInsensitive throws when the attribute is missing, so check first: without a path the volume's
            // images are in the folder of its VikingXML (the address the constructor kept), as a fresh Nornir build writes it.
            if (volumeElement.HasAttributeCaseInsensitive("path"))
                this._Host = volumeElement.GetAttributeCaseInsensitive("path").Value;
            else if (this._Host is not null && IsVolumeDescriptionFile(this._Host))
                this._Host = RemoveXMLExtension(this._Host);
            else if (this._Host is null)
            {
                //Without a path Viking cannot find the volume's images; stop with a clear reason instead of failing on _Host below.
                throw new ArgumentException("Could not find the \"path\" attribute in this volume's description (VikingXML), so Viking " +
                    "does not know where the volume's images are. The volume's description is probably out of date; " +
                    "ask the person who manages this volume to update it.");
            }

            //Remove a trailing slash
            if (this._Host.EndsWith("/"))
                this._Host = this._Host.TrimEnd('/');

            try
            {
                if (volumeElement.GetAttributeCaseInsensitive("UniqueID") != null)
                    this._UniqueID = volumeElement.GetAttributeCaseInsensitive("UniqueID").Value;
            }
            catch (XMLMissingDataException e) { Trace.WriteLine($"Optional {e}"); }

            return;
        }

        /// <summary>
        /// Fetch the root <Volume> element from the XML
        /// </summary>
        /// <param name="reader"></param>
        /// <returns></returns>
        public static XElement GetVolumeElement(XDocument reader)
        {
            //Search for the correct node in the XML
            IEnumerable<XElement> VolumeElements = reader.Elements().Where(e => e.Name.LocalName == "Volume");
            if (VolumeElements.Count() == 0)
            {
                Trace.WriteLine("No volume node found in the XML", "VolumeModel");
                throw new InvalidDataException("No volume node found in the VikingXML");
            }

            return VolumeElements.First();
        }

        /// <summary>
        /// Only allow one initialization at a time
        /// </summary>
        private readonly SemaphoreSlim InitializeLock = new(1);
        public async Task Initialize(CancellationToken token, IProgress<ProgressInfo> workerThread = null)
        {

            if (IsInitialized)
                return;

            try
            {
                await InitializeLock.WaitAsync(token).ConfigureAwait(false);
                if (IsInitialized || token.IsCancellationRequested)
                    return;

                XDocument reader = this.VolumeXML;

                int NumStosFiles = System.Convert.ToInt32(VolumeElement.GetAttributeCaseInsensitive("num_stos").Value);
                int NumSections = System.Convert.ToInt32(VolumeElement.GetAttributeCaseInsensitive("num_sections").Value);

                List<Task<Section>> ListSectionLoadingTasks = new(NumSections);
                List<Task<LoadStosResult>> ListStosLoadingTasks = new(NumStosFiles);

                bool HaveVolumeStosZip = false;
                try
                {
                    if (VolumeElement.HasAttributeCaseInsensitive("StosZip"))
                    {
                        string StosZipFileName = VolumeElement.GetAttributeCaseInsensitive("StosZip").Value;
                        workerThread?.Report(new ProgressInfo($"Loading compressed transform file {StosZipFileName}", 0));
                        using (LoadStageTimings.Start(LoadStageTimings.StosZipFetch, StosZipFileName))
                            HaveVolumeStosZip = await FetchStosZip(new Uri($"{Host}/{StosZipFileName}"), this.UserCredentials, this.Paths.ServerStosCachePath).ConfigureAwait(false);
                    }
                }
                catch (XMLMissingDataException e)
                {
                    Trace.WriteLine($"Optional {e.Message}");
                }

                int countStos = 0;
                int countSections = 0;

                //var stosFactory = new TaskFactory<LoadStosResult>(TaskCreationOptions.PreferFairness, TaskContinuationOptions.NotOnCanceled | TaskContinuationOptions.NotOnFaulted);
                //var sectionFactory = new TaskFactory<Section>(TaskCreationOptions.PreferFairness, TaskContinuationOptions.NotOnCanceled | TaskContinuationOptions.NotOnFaulted);

                //LoadDefaultsFromXML(VolumeElement);

                List<string> stosGroupOrder = [];

                foreach (XNode node in VolumeElement.Nodes().ToList<XNode>())
                {
                    if (node.NodeType == System.Xml.XmlNodeType.Whitespace)
                        continue;

                    if (node is not XElement elem)
                        continue;

                    //Fetch the name if we know it
                    switch (elem.Name.LocalName.ToLower())
                    {
                        case "stosgroup":
                            stosGroupOrder.Add(elem.GetAttributeCaseInsensitive("Name").Value);
                            countStos = await QueueStosGroupAsync(elem, ListStosLoadingTasks, NumStosFiles, countStos, workerThread).ConfigureAwait(false);
                            break;
                        case "stos":
                            string bareGroup = BareStosGroupName(elem);
                            if (!stosGroupOrder.Contains(bareGroup))
                                stosGroupOrder.Add(bareGroup);
                            QueueStosLoad(elem, HaveVolumeStosZip, stosGroupName: null, ListStosLoadingTasks, NumStosFiles, ref countStos, workerThread);
                            break;
                        case "sections":
                            using (LoadStageTimings.Start(LoadStageTimings.SectionQueue))
                            {
                                foreach (XElement sectionElem in elem.Elements().Where(e => string.Equals(e.Name.LocalName, "Section", StringComparison.OrdinalIgnoreCase)))
                                {
                                    QueueSectionLoad(sectionElem, ListSectionLoadingTasks, NumSections, ref countSections, workerThread, token);
                                }
                            }
                            break;
                        case "section":
                            QueueSectionLoad(elem, ListSectionLoadingTasks, NumSections, ref countSections, workerThread, token);
                            break;
                        case "ocptileserver":
                            TileServerInfo info = TileServerInfo.CreateFromElement(elem);
                            this.TileServerList.Add(info);
                            break;

                        case "scale":
                            this._DefaultXYScale = elem.ParseScale();
                            break;

                        default:
                            break;
                    }
                }

                using (LoadStageTimings.Start(LoadStageTimings.SectionParse))
                    await WaitForCreateSectionThreads(ListSectionLoadingTasks, workerThread, token).ConfigureAwait(false);

                using (LoadStageTimings.Start(LoadStageTimings.StosParseWait))
                    await WaitForLoadStosTransformThreads(ListStosLoadingTasks, workerThread, token).ConfigureAwait(false);

                this.DefaultVolumeTransform = ChooseDefaultVolumeTransform(this.DefaultStosGroup, stosGroupOrder, VolumeTransformNames, this.DefaultVolumeTransform);

                using (LoadStageTimings.Start(LoadStageTimings.CreateVolumeTransforms))
                    CreateVolumeTransforms(workerThread);

                workerThread?.Report(new ProgressInfo("Done!", 100, 100));

                Interlocked.Exchange(ref _Initialized, 1);
            }
            finally
            {
                VolumeXML = null;
                InitializeLock.Release();
            }
        }

        /// <summary>
        /// The transform group a bare &lt;stos&gt; element (one outside a &lt;StosGroup&gt;) belongs to: its <c>GroupName</c>
        /// attribute, else "<c>type</c> <c>pixelSpacing</c>" (e.g. "Grid 1").
        /// </summary>
        internal static string BareStosGroupName(XElement stosElement)
        {
            XAttribute groupNameAttribute = stosElement.Attribute("GroupName");
            if (groupNameAttribute != null)
                return groupNameAttribute.Value;

            int pixelSpacing = System.Convert.ToInt32(stosElement.GetAttributeCaseInsensitive("pixelSpacing").Value);
            string type = stosElement.GetAttributeCaseInsensitive("type").Value;
            return $"{type} {pixelSpacing}";
        }

        /// <summary>
        /// The volume's default transform, chosen once every .stos has loaded: the VikingXML <c>DefaultStosGroup</c> when it
        /// loaded, else the first group in the file that loaded. A group's place in the file is its first &lt;StosGroup&gt;
        /// element or its first bare &lt;stos&gt; element (<see cref="BareStosGroupName"/>; RPC3 lists bare stos of
        /// SliceToVolumeLinear1 before SliceToVolume1). <paramref name="fallback"/> is kept only when no listed group loaded.
        /// The default used to be whichever group's first .stos finished loading first, a race that DefaultStosGroup did
        /// not settle (Docs RC, 2026-12-06); the volume-position cache and the starting transform depend on it.
        /// </summary>
        internal static string ChooseDefaultVolumeTransform(string defaultStosGroup, IReadOnlyList<string> stosGroupsInFileOrder,
            ICollection<string> loadedTransformNames, string fallback)
        {
            if (!string.IsNullOrEmpty(defaultStosGroup) && loadedTransformNames.Contains(defaultStosGroup))
                return defaultStosGroup;

            if (!string.IsNullOrEmpty(defaultStosGroup))
                Trace.WriteLine($"DefaultStosGroup '{defaultStosGroup}' did not load; using the first StosGroup that did", "Volume");

            return stosGroupsInFileOrder.FirstOrDefault(loadedTransformNames.Contains) ?? fallback;
        }

        private async Task<int> QueueStosGroupAsync(
            XElement stosGroupElem,
            List<Task<LoadStosResult>> listStosLoadingTasks,
            int numStosFiles,
            int countStos,
            IProgress<ProgressInfo> workerThread)
        {
            string groupName = stosGroupElem.GetAttributeCaseInsensitive("Name").Value;

            bool haveGroupZip = false;
            if (stosGroupElem.HasAttributeCaseInsensitive("zip"))
            {
                string zipFileName = stosGroupElem.GetAttributeCaseInsensitive("zip").Value;
                StosGroupZipPaths[groupName] = zipFileName;
                workerThread?.Report(new ProgressInfo($"Loading compressed transform file {zipFileName}", 0));
                using (LoadStageTimings.Start(LoadStageTimings.StosZipFetch, groupName))
                {
                    haveGroupZip = await FetchStosZip(
                        new Uri($"{Host}/{zipFileName}"),
                        this.UserCredentials,
                        this.Paths.GetServerStosCachePath(groupName)).ConfigureAwait(false);
                }
            }

            using (LoadStageTimings.Start(LoadStageTimings.StosQueue, groupName))
            {
                foreach (XElement stosElem in stosGroupElem.Elements().Where(e => string.Equals(e.Name.LocalName, "stos", StringComparison.OrdinalIgnoreCase)))
                {
                    QueueStosLoad(stosElem, haveGroupZip, groupName, listStosLoadingTasks, numStosFiles, ref countStos, workerThread);
                }
            }

            return countStos;
        }

        private void QueueStosLoad(
            XElement elem,
            bool haveStosCache,
            string stosGroupName,
            List<Task<LoadStosResult>> listStosLoadingTasks,
            int numStosFiles,
            ref int countStos,
            IProgress<ProgressInfo> workerThread)
        {
            string stosFileName = elem.GetAttributeCaseInsensitive("path").Value;
            int progressPercent = numStosFiles > 0 ? (countStos * 100) / numStosFiles : 100;
            countStos++;
            workerThread?.Report(new ProgressInfo($"Loading {stosFileName}", progressPercent));
            listStosLoadingTasks.Add(LoadStos(elem, haveStosCache, stosGroupName));
        }

        private void QueueSectionLoad(
            XElement elem,
            List<Task<Section>> listSectionLoadingTasks,
            int numSections,
            ref int countSections,
            IProgress<ProgressInfo> workerThread,
            CancellationToken token)
        {
            string sectionPath = elem.HasAttributeCaseInsensitive("path") ? elem.GetAttributeCaseInsensitive("path").Value : "";
            int progressPercent = numSections > 0 ? (countSections * 100) / numSections : 100;
            countSections++;
            workerThread?.Report(new ProgressInfo($"Queueing {sectionPath}", progressPercent));

            Section newSection = new(this, sectionPath, elem);
            listSectionLoadingTasks.Add(newSection.InitializeFromXML(elem, token));
        }

        /// <summary>Each StosGroup's <c>zip</c> attribute (volume-relative), for <see cref="GroupFolderStosUri"/>.</summary>
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> StosGroupZipPaths = new(StringComparer.Ordinal);

        /// <summary>
        /// Where Nornir keeps a group's .stos files: <c>{zip folder}/{group name}/{file}</c> (the zip is
        /// <c>{Block}/{group}.zip</c>, the files <c>{Block}/{group}/</c>). The VikingXML <c>stos/@path</c> is the bare file name,
        /// which the volume root does not serve, so without this a group whose zip could not be fetched failed entirely
        /// (Docs RC, 2026-12-06, RC1). Null when the group has no zip or the name is not a bare file name.
        /// </summary>
        internal static Uri? GroupFolderStosUri(string host, string? zipRelativePath, string? groupName, string stosFileName)
        {
            if (string.IsNullOrWhiteSpace(zipRelativePath) || string.IsNullOrWhiteSpace(groupName)
                || stosFileName.IndexOfAny(['/', '\\']) >= 0)
                return null;

            string zipFolder = zipRelativePath!.Replace('\\', '/');
            int slash = zipFolder.LastIndexOf('/');
            zipFolder = slash < 0 ? string.Empty : zipFolder.Substring(0, slash + 1);
            return new Uri(VolumePath.Combine(host, zipFolder + groupName + "/" + stosFileName));
        }

        /// <summary>Limits concurrent .stos downloads from the server.</summary>
        private static readonly SemaphoreSlim StosServerFetchSemaphore = new(32);

        private async Task<LoadStosResult> LoadStos(XElement elem, bool HaveStosCache, string stosGroupName = null)
        {
            LoadStosResult result = null;
            string stosFileName = elem.GetAttributeCaseInsensitive("path").Value;
            Uri stosPath = new(VolumePath.Combine(this.Host, stosFileName));

            try
            {
                if (HaveStosCache)
                {
                    var stosFileCacheFullPath = System.IO.Path.Combine(this.Paths.GetServerStosCachePath(stosGroupName), stosFileName);
                    if (System.IO.File.Exists(stosFileCacheFullPath))
                    {
                        try
                        {
                            result = await LoadStosResult.LoadAsync(stosFileCacheFullPath, elem).ConfigureAwait(false);
                        }
                        catch (Exception e)
                        {
                            Console.WriteLine($"Exception loading {stosFileCacheFullPath}.\n{e?.InnerException}");
                            Trace.WriteLine($"Exception loading {stosFileCacheFullPath}.\n{e?.InnerException}");
                            throw;
                        }
                    }
                }

                //Load from server if it is not in the zip
                if (result is null)
                {
                    //    Trace.WriteLine("Loading " + StosFileName + " from HTTP Server", "VolumeModel");
                    // A volume can queue ~1800 stos loads at once. Cap simultaneous server fetches so the burst
                    // of new connections is not refused by the server or firewall.
                    await StosServerFetchSemaphore.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        result = await LoadStosResult.LoadAsync(stosPath, this.UserCredentials, elem).ConfigureAwait(false);

                        // ParseStos answers a 404 with a null transform: try the group's own folder next to its zip.
                        if (result?.Transform is null
                            && stosGroupName is not null
                            && StosGroupZipPaths.TryGetValue(stosGroupName, out string? zipPath)
                            && GroupFolderStosUri(this.Host, zipPath, stosGroupName, stosFileName) is Uri groupFolderPath)
                        {
                            Trace.WriteLine($"{stosPath} did not load; trying {groupFolderPath}");
                            stosPath = groupFolderPath;
                            result = await LoadStosResult.LoadAsync(stosPath, this.UserCredentials, elem).ConfigureAwait(false);
                        }
                    }
                    catch (Exception e)
                    {
                        Console.WriteLine($"Exception loading {stosPath}.\n{e?.InnerException}");
                        Trace.WriteLine($"Exception loading {stosPath}.\n{e?.InnerException}");
                        throw;
                    }
                    finally
                    {
                        StosServerFetchSemaphore.Release();
                    }
                }
            }
            finally
            {
            }

            if (result != null)
            {
                try
                {
                    await OnStosTransformLoadComplete(result.Transform, result.element, stosGroupName).ConfigureAwait(false);
                }
                finally
                {
                }
            }

            return result;
        }

        private readonly List<string> _StosLoadFailures = new();

        /// <summary>
        /// Paths of .stos files that answered the server with an error (after retries) and so have no transform.
        /// Filled during <see cref="Initialize"/>; empty when every transform loaded.
        /// </summary>
        public IReadOnlyList<string> StosLoadFailures
        {
            get { lock (_StosLoadFailures) return _StosLoadFailures.ToArray(); }
        }

        /// <summary>Not readonly: tests build the volume without its constructor, so it is created on first use.</summary>
        private HashSet<(string Group, int MappedSection)> _StosLoadFailedSections;

        private HashSet<(string Group, int MappedSection)> StosLoadFailedSections =>
            _StosLoadFailedSections ?? System.Threading.Interlocked.CompareExchange(ref _StosLoadFailedSections, new(), null) ?? _StosLoadFailedSections;

        /// <summary>
        /// True when the .stos that maps <paramref name="mappedSection"/> in the transform group <paramref name="transformGroup"/>
        /// failed to load (<see cref="StosLoadFailures"/>): the volume aligns the section, but the group has no entry for it.
        /// It is drawn by identity, as the reference section is, but it has no volume basis, so the stored volume cache
        /// must not be written for it (<c>IDefaultVolumeTransformProvider</c>).
        /// </summary>
        public bool StosLoadFailed(string transformGroup, int mappedSection)
        {
            if (transformGroup is null)
                return false;

            var failed = StosLoadFailedSections;
            lock (failed)
                return failed.Contains((transformGroup, mappedSection));
        }

        /// <summary>Records that the .stos mapping <paramref name="mappedSection"/> in <paramref name="transformGroup"/> did not load (<see cref="StosLoadFailed"/>).</summary>
        public void RecordStosLoadFailure(string transformGroup, int mappedSection)
        {
            var failed = StosLoadFailedSections;
            lock (failed)
                failed.Add((transformGroup, mappedSection));
        }

        /// <summary>
        /// Every section that is <see cref="StosLoadFailed"/> in any transform group, sorted: the sections whose .stos failed and
        /// those registered through them (<see cref="RecordStosChainFailures"/>). Annotations on them cannot be saved.
        /// </summary>
        public IReadOnlyList<int> StosLoadFailedSectionNumbers
        {
            get
            {
                var failed = StosLoadFailedSections;
                lock (failed)
                    return failed.Select(f => f.MappedSection).Distinct().OrderBy(s => s).ToArray();
            }
        }

        /// <summary>
        /// Extends <see cref="StosLoadFailed"/> from each failed section to every section registered through it. In a chained
        /// group (RC1, RC2: <c>0003-0002</c>, <c>0002-0001</c>) a section's .stos maps it onto its neighbour, and only the
        /// composition with the neighbour's own transform places it in the volume. When the neighbour's .stos failed, the
        /// neighbour has no entry, becomes a root of the registration tree and passes nothing down, so every section below it
        /// keeps a transform into the neighbour's section space. That is not a volume basis, so those sections are flagged
        /// too, and saves and Update Volume Positions refuse them as they refuse the failed section. They are still drawn by
        /// that transform, which keeps them in place against the failed section (drawn by identity).
        /// </summary>
        private void RecordStosChainFailures(string transformGroup, RegistrationTree tree)
        {
            Queue<int> below = new();
            foreach (RegistrationTreeNode node in tree.Nodes.Values)
            {
                if (StosLoadFailed(transformGroup, node.SectionNumber))
                    node.Children.ForEach(below.Enqueue);
            }

            HashSet<int> visited = [];
            while (below.Count > 0)
            {
                int section = below.Dequeue();
                if (!visited.Add(section))
                    continue;

                RecordStosLoadFailure(transformGroup, section);
                if (tree.Nodes.TryGetValue(section, out RegistrationTreeNode node))
                    node.Children.ForEach(below.Enqueue);
            }
        }

        private readonly SemaphoreSlim StosTransformLoadSemaphore = new(1);
        private async Task OnStosTransformLoadComplete(ITransform Transform, XElement element, string stosGroupName = null)
        {
            try
            {
                await StosTransformLoadSemaphore.WaitAsync().ConfigureAwait(false);
                string groupName;
                if (!string.IsNullOrEmpty(stosGroupName))
                {
                    groupName = stosGroupName;
                }
                else
                {
                    groupName = BareStosGroupName(element);
                }

                if (false == VolumeTransformNames.Contains(groupName))
                {
                    VolumeTransformNames.Add(groupName);
                }

                if (this.DefaultVolumeTransform is null || this.DefaultVolumeTransform == "None")
                    this.DefaultVolumeTransform = groupName;

                if (Transform != null)
                {
                    //IContinuousTransform stosTransform = EnsureTransformIsContinuous(CreateStosGridTransformObj.stosTransform);
                    ITransform stosTransform = Transform;
                    StosTransformInfo info = (stosTransform as ITransformInfo)?.Info as StosTransformInfo;
                    SortedList<int, ITransform> transformDict = null;
                    if (this.Transforms.TryGetValue(groupName, out var transform))
                    {
                        transformDict = transform;
                    }
                    else
                    {
                        transformDict = [];
                        Transforms.Add(groupName, transformDict);
                    }

                    if (transformDict.ContainsKey(info.MappedSection))
                    {
                        Console.WriteLine($"Volume stos mapping already contains {info}");
                    }
                    else
                    {
                        transformDict.Add(info.MappedSection, stosTransform);
                    }
                }
                else
                {
                    Trace.WriteLine($"Could not load stos file: {element}");
                    if (int.TryParse(element?.GetAttributeCaseInsensitive("mappedSection")?.Value, out int failedSection))
                        RecordStosLoadFailure(groupName, failedSection);
                }
            }
            finally
            {
                StosTransformLoadSemaphore.Release();
            }
        }


        private IContinuousTransform EnsureTransformIsContinuous(ITransform transform)
        {
            if (transform as IContinuousTransform is null)
            {
                Geometry.Transforms.StosTransformInfo info = ((ITransformInfo)transform).Info as Geometry.Transforms.StosTransformInfo;
                string SerializerCacheFullPath = System.IO.Path.Combine(this.Paths.StosCacheDir, info.GetCacheFilename(".stos_bin"));
                return Serialization.LoadOrCreateContinuousTransform(SerializerCacheFullPath, transform as IDiscreteTransform);
            }

            return transform as IContinuousTransform;
        }

        /// <summary>
        /// Displays a string in the UI as sections load
        /// </summary>
        /// <param name="ListSectionThreadingObj"></param>
        /// <param name="workerThread"></param>
        private async Task WaitForLoadStosTransformThreads(List<Task<LoadStosResult>> ListStosTransformTasks, IProgress<ProgressInfo> workerThread, CancellationToken token)
        {
            workerThread?.Report(new ProgressInfo("Waiting for Stos Transform Loading Threads", 0));
            int countFinished = 0;
            int NumStosFiles = ListStosTransformTasks.Count;

            while (ListStosTransformTasks.Count > 0)
            {
                Task<LoadStosResult>[] stosTasks = [.. ListStosTransformTasks];

                var completedTask = await System.Threading.Tasks.Task.WhenAny(stosTasks).ConfigureAwait(false);

                if (token.IsCancellationRequested)
                    throw new TaskCanceledException("WaitForLoadStosTransformThreads cancelled by token");

                LoadStosResult result = completedTask.Result;
                ListStosTransformTasks.Remove(completedTask);

                /*
                LoadStosResult result = await stosTasks[0];
                ListStosTransformTasks.RemoveAt(0);
                */

                //Test to see if the wait state is set 
                countFinished++;
                int Progress = NumStosFiles > 0 ? (countFinished * 100) / NumStosFiles : 100;
                if (result.Transform is null)
                {
                    string failedPath = result.element?.GetAttributeCaseInsensitive("path")?.Value ?? result.element?.ToString() ?? "unknown";
                    Trace.WriteLine($"No transform loaded for .stos {failedPath}; the section pair is drawn without it.", "VolumeModel");
                    lock (_StosLoadFailures)
                        _StosLoadFailures.Add(failedPath);
                    workerThread?.Report(new ProgressInfo($"Failed Loading {result.element}", Progress, 100));
                    continue;
                }
                else
                {
                    workerThread?.Report(new ProgressInfo($"Loaded {result.Transform}", Progress, 100));
                }
            }
        }


        /// <summary>
        /// Displays a string in the UI as sections load
        /// </summary>
        /// <param name="ListSectionThreadingObj"></param>
        /// <param name="workerThread"></param>
        private async Task WaitForCreateSectionThreads(List<Task<Section>> ListSectionThreadingObj, IProgress<ProgressInfo> workerThread, CancellationToken token)
        {
            workerThread.Report(new ProgressInfo("Waiting for Section Loading Threads", 0));

            var taskArray = ListSectionThreadingObj.ToArray();
            int countFinished = 0;
            int NumSections = taskArray.Length;
            while (taskArray.Length > 0)
            {
                int iCompleted = Task.WaitAny(taskArray, token);
                var Section = taskArray[iCompleted].Result;
                taskArray = taskArray.RemoveAt(iCompleted);

                //var Section = await taskArray[0];
                //taskArray = taskArray.RemoveAt(0);

                countFinished++;
                int Progress = NumSections > 0 ? (countFinished * 100) / NumSections : 100;

                OnSectionLoadComplete(Section);
                workerThread?.Report(new ProgressInfo($"Loaded {Section}", Progress));
            }
        }

        //readonly SemaphoreSlim loadSectionSemaphore = new SemaphoreSlim(1);

        /// <summary>
        /// Called on the main thread after a section has loaded on a worker thread
        /// </summary>
        private void OnSectionLoadComplete(Section section)
        {
            try
            {
                //await loadSectionSemaphore.WaitAsync();

                foreach (string name in section.ChannelNames)
                {
                    AddChannel(name);
                }

                this.AddTileServerToSectionMappings(section);

                if (this.DefaultTileset != null)
                {
                    if (section.ChannelNames.Contains(DefaultTileset))
                    {
                        section.DefaultTileset = DefaultTileset;
                    }
                }

                this.Sections.Add(section.Number, section);
            }
            finally
            {
                //loadSectionSemaphore.Release();
            }

            //return section;
        }

        private void AddTileServerToSectionMappings(Section section)
        {
            foreach (TileServerInfo tileserver in this.TileServerList)
            {
                section.AddOCPTileserver(tileserver);
            }
        }


        private static ITransform LoadSerializedTransformFromCache(string CacheStosPath, StosTransformInfo _ControlToVolumeInfo, StosTransformInfo _SectionToControlInfo)
        {
            ITransform cachedTransform = null;

            throw new NotImplementedException("This path needs to be updated so binary encoded transforms are written and read");

            try
            {
                if (Geometry.Global.IsCacheFileValid(CacheStosPath, [_ControlToVolumeInfo.LastModified, _SectionToControlInfo.LastModified, Global.OldestValidCachedTransform, Global.OldestValidStosDerivedCache]))
                {
                    string outString = $"Loading from JSON cache: {_SectionToControlInfo.MappedSection} to {_ControlToVolumeInfo.ControlSection}";
                    Trace.WriteLine(outString);
                    using Stream binFile = System.IO.File.OpenRead(CacheStosPath);
                    //cachedTransform = JsonTransformSerializer.Deserialize(binFile); 
                }
                else
                {
                    Geometry.Global.TryDeleteCacheFile(CacheStosPath);
                }
            }
            catch (Exception)
            {
                Trace.WriteLine($"Exception loading {CacheStosPath}, deleting");
                Geometry.Global.TryDeleteCacheFile(CacheStosPath);

                return null;
            }

            return cachedTransform;
        }

        private static async Task<IContinuousTransform> LoadStosFromCache(string CacheStosPath, StosTransformInfo ControlToVolumeInfo, StosTransformInfo SectionToControlInfo)
        {
            DiscreteTransformWithContinuousFallback continuousTransform = null;
            try
            {
                if (Geometry.Global.IsCacheFileValid(CacheStosPath, [ControlToVolumeInfo.LastModified, SectionToControlInfo.LastModified, Global.OldestValidCachedTransform, Global.OldestValidStosDerivedCache]))
                {
                    string outString =
                        $"Loading from ITK string cache: {SectionToControlInfo.MappedSection} to {ControlToVolumeInfo.ControlSection}";
                    Trace.WriteLine(outString);
                    DateTime CacheLastModifiedUtc = System.IO.File.GetLastWriteTimeUtc(CacheStosPath);
                    StosTransformInfo stosInfo = new(ControlToVolumeInfo.ControlSection, SectionToControlInfo.MappedSection, CacheLastModifiedUtc);
                    using Stream stostext = System.IO.File.OpenRead(CacheStosPath) as Stream;
                    var cachedTransform = await TransformFactory.ParseStos(stostext,
                        stosInfo,
                        1).ConfigureAwait(false);

                    if (cachedTransform is IContinuousTransform transform)
                        return transform;

                    if (cachedTransform is not IDiscreteTransform)
                        throw new NullReferenceException($"Unable to load {stostext} for {stosInfo}");

                    continuousTransform = new DiscreteTransformWithContinuousFallback(cachedTransform as IDiscreteTransform,
                        new RBFTransform(((ITransformControlPoints)cachedTransform).MapPoints, stosInfo),
                        stosInfo);
                }
                else
                {
                    Geometry.Global.TryDeleteCacheFile(CacheStosPath);
                }
            }
            catch (Exception)
            {
                Trace.WriteLine($"Exception loading {CacheStosPath}, deleting");
                Geometry.Global.TryDeleteCacheFile(CacheStosPath);

                return null;
            }

            return continuousTransform;
        }

        /// <summary>
        /// Write the straight ITK format transform to the cache file
        /// </summary>
        /// <param name="CacheStosPath"></param>
        /// <param name="itkTransform"></param>
        /// <returns></returns>
        private static void SaveSerializedTransformToCache(string CacheStosPath, IITKSerialization itkTransform)
        {
            //TODO: This was a binary formatted file before the port to being a modern SDK project.  It should be converted to a binary format again, or the serialization should be updated to use a more efficient format.

            using Stream binFile = System.IO.File.OpenWrite(CacheStosPath);
            using StreamWriter streamWriter = new(binFile, System.Text.Encoding.UTF8, 1024, true)
            {
                AutoFlush = true
            };

            string itk = itkTransform.GetITKTransform();
            streamWriter.Write(itk);
        }

        private static void SaveStosToCache(string CacheStosPath, IITKSerialization itkTransform, StosTransformInfo ControlToVolumeInfo, StosTransformInfo SectionToControlInfo)
        {
            using StreamWriter fs = System.IO.File.CreateText(CacheStosPath);
            fs.WriteLine(ControlToVolumeInfo.ToString());
            fs.WriteLine(SectionToControlInfo.ToString());

            string itk = itkTransform.GetITKTransform();
            fs.WriteLine(itk);
        }


        /// <summary>
        /// Adds a transform to each section mapping it into each of the volume spaces we found
        /// </summary>
        public void CreateVolumeTransforms(IProgress<ProgressInfo> workerThread)
        {
            foreach (string transformKey in Transforms.Keys)
            {
                //The transform list is sorted by which section the transform maps from. 
                //Next we'll add transfroms so every transform maps from the mapped section to section #1
                SortedList<int, ITransform> TList = Transforms[transformKey];

                //Create a registration chain so we know what order to register the sections in
                RegistrationTree tree = RegistrationTree.Build(TList, Sections.Keys);
                RecordStosChainFailures(transformKey, tree);

                int iSectionProgress = 0;
                //OK, walk the tree, adding from the root nodes down
                foreach (RegistrationTreeNode rootnode in tree.RootNodes.Values)
                {
                    Queue<int> SafeNodes = new();
                    SafeNodes.Enqueue(rootnode.SectionNumber);

                    while (SafeNodes.Count > 0)
                    {
                        int ControlSection = SafeNodes.Dequeue();
                        RegistrationTreeNode ControlNode = tree.Nodes[ControlSection];

                        ITransform ControlTrans = null;
                        IContinuousTransform ContinuousControlTransform = null;

                        //Find the section that can map our transform
                        if (TList.TryGetValue(ControlNode.SectionNumber, out var value))
                        {
                            //string outString = "Loading continuous transform for control section: " + ControlSection.ToString();
                            //workerThread.Report((iSectionProgress * 100) / TList.Count, outString);
                            ControlTrans = value;
                        }

                        foreach (int childSection in ControlNode.Children)
                        {
                            iSectionProgress++;
                            ITransform trans = TList[childSection];
                            if (((ITransformInfo)trans)?.Info is not StosTransformInfo info)
                                continue;

                            if (false == Sections.ContainsKey(info.MappedSection))
                                continue;

                            //Add this mapping to our dictionary:
                            if (SectionToReferenceSectionBelow.ContainsKey(info.MappedSection) == false)
                            {
                                SectionToReferenceSectionBelow.Add(info.MappedSection, info.ControlSection);
                            }

                            //NOTE: Assumes volumes use the same mappings across all downsamplings
                            //Sections should register to section 1, but if a volume hasn't finished registration or was done in parts we may register to a section other than 1
                            //Debug.Assert(addTrans.ControlSection == 1);

                            //   Trace.WriteLine(outString, "VolumeModel");

                            if (ControlTrans != null)
                            {
                                StosTransformInfo ControlInfo = ((ITransformInfo)ControlTrans)?.Info as StosTransformInfo;
                                var transformInfo = ((ITransformInfo)trans)?.Info;
                                string CacheStosPath = Paths.GetITKSCacheName(info.MappedSection, ControlInfo.ControlSection);
                                string CacheSerializedPath = Paths.GetSerializerCacheName(info.MappedSection, ControlInfo.ControlSection);
                                TList[childSection] = LoadStosFromCache(CacheStosPath, ControlInfo, info).GetAwaiter().GetResult();
                                //TList[childSection] = LoadSerializedTransformFromCache(CacheSerializedPath, ControlInfo, info);

                                //CalculateSliceToVolume = true; 
                                if (TList[childSection] is null)
                                {
                                    if (ContinuousControlTransform is null)
                                    {
                                        //This line creating continuous transforms can be slow.
                                        ContinuousControlTransform = EnsureTransformIsContinuous(ControlTrans);
                                        //Replace the discreet transform with the continuous version for future use
                                        TList[ControlNode.SectionNumber] = ContinuousControlTransform;
                                    }

                                    try
                                    {
                                        string outString = $"Adding transforms: {trans} to {ControlTrans}";
                                        workerThread.Report(new ProgressInfo(outString, (iSectionProgress * 100) / TList.Count, 100));

                                        TList[childSection] = ContinuousControlTransform.TransformTransform((trans as ITransformControlPoints), trans.GetType());

                                        //(ContinuousControlTransform as IMemoryMinimization)?.MinimizeMemory();
                                        /*
                                        TList[childSection] = TriangulationTransform.Transform(ControlTrans,
                                                                                               trans,
                                                                                               new StosTransformInfo(ControlInfo.ControlSection, info.MappedSection,
                                                                                               StosTransformInfo.Merge(ControlInfo, transformInfo)));
                                                                                               */
                                    }
                                    catch (Exception)
                                    {
                                        Trace.WriteLine(
                                            $"Exception adding transforms {trans} to {ControlTrans}");
                                        trans = TList[childSection];
                                    }

                                    if (TList[childSection] is IITKSerialization itkTransform)
                                    {
                                        try
                                        {
                                            SaveSerializedTransformToCache(CacheSerializedPath, itkTransform);
                                        }
                                        catch (System.Text.Json.JsonException)
                                        {

                                            System.Diagnostics.Debugger.Break();
                                        }
                                        SaveStosToCache(CacheStosPath, itkTransform, ControlInfo, info);
                                    }
                                }
                                else
                                {
                                    string outString = $"Loading transforms from Cache: {trans} to {ControlTrans}";
                                    workerThread.Report(new ProgressInfo(outString, (iSectionProgress * 100) / TList.Count, 100));
                                }
                            }

                            SafeNodes.Enqueue(childSection);
                        }
                    }
                }
            }
        }
    }
}
