using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Viking.Common;
using Viking.UI;

namespace Viking
{
    internal class LocalTextureCacheEntry : CacheEntry<string>
    {
        public LocalTextureCacheEntry(string filename)
            : this(new FileInfo(filename))
        {
        }

        public LocalTextureCacheEntry(FileInfo fileinfo)
            : base(fileinfo.FullName)
        {
            this.Size = fileinfo.Length;
            this.LastAccessed = fileinfo.LastAccessTimeUtc;
        }

        public override void Dispose()
        {
        }
    }

    /// <summary>
    /// This class manages all requests for textures
    /// </summary>
    class LocalTextureCache : TimeQueueCache<string, LocalTextureCacheEntry, byte[], FileStream>
    {
        /// <summary>
        /// Size limit of the on-disk texture cache: 1 GiB. PROVISIONAL: no recorded source; an operator decision or the
        /// disk use of a typical annotation session would settle it.
        /// </summary>
        private const long MaxCacheBytes = 1L << 30;

        public LocalTextureCache()
        {
            //Create the cache directory if it does not exist
            if (System.IO.Directory.Exists(State.CachePath) == false)
                System.IO.Directory.CreateDirectory(State.CachePath);

            //Search the cache directory and create a list of existing files
            //            string[] dirs = System.IO.Directory.GetDirectories(State.CachePath);

            //Have a bigger cache on disk for textures
            this.MaxCacheSize = MaxCacheBytes;
        }

        public async Task PopulateCache(string Path, CancellationToken token) => await _PopulateCacheThreadStart(Path, token);//Action<string> checkAction = new Action<string>(_PopulateCacheThreadStart);//checkAction.BeginInvoke(Path, null, null); 

        /// <summary>
        /// Add all textures found under the specified directory to the cache
        /// </summary>
        /// <param name="path">Root directory to scan.</param>
        /// <param name="token">Cancels the scan.</param>
        private async System.Threading.Tasks.Task _PopulateCacheThreadStart(string path, CancellationToken token)
        {
            DateTime Start = DateTime.Now;
            Trace.WriteLine("Populating cache", "TextureUse");
            DirectoryInfo dirinfo = new(path);
            if (false == dirinfo.Exists)
            {
                dirinfo.Create();
            }

            await CheckDirectory(dirinfo, token);

            TimeSpan elapsed = new(DateTime.Now.Ticks - Start.Ticks);
            Trace.WriteLine("Finish cache populate: " + elapsed.ToString(), "TextureUse");
        }

        /// <summary>
        /// Recursively check the supplied directory and all subdirectories, adding files to cache lists
        /// </summary>
        /// <param name="path">Directory to scan.</param>
        /// <param name="token">Cancels the scan.</param>
        private async Task CheckDirectory(DirectoryInfo path, CancellationToken token)
        {
            if (path.Exists == false)
                return;

            System.Collections.Generic.List<Task> listTasks = new(128);
            foreach (var subdir in path.EnumerateDirectories())
            {
                if (token.IsCancellationRequested)
                    return;

                listTasks.Add(CheckDirectory(subdir, token));
            }

            foreach (var file in path.EnumerateFiles())
            {
                LocalTextureCacheEntry entry = new(file);

                if (!AddEntry(entry))
                {
                    entry.Dispose();
                    entry = null;
                }

                if (token.IsCancellationRequested)
                    return;
            }

            await Task.WhenAll(listTasks);

            return;
        }

        //      static public List<int> AllocatedTextures = new List<int>();
        protected override FileStream Fetch(LocalTextureCacheEntry entry)
        {
            FileStream? stream = null;

            if (System.IO.File.Exists(entry.Key))
            {
                try
                {
                    stream = new FileStream(entry.Key, FileMode.Open, FileAccess.Read);
                }
                catch (System.IO.IOException)
                {
                    //Couldn't open the file, return null
                    return null;
                }
            }

            return stream;
        }


        /// <summary>
        /// Creates a file for the texture passed.
        /// </summary>
        /// <param name="filename"></param>
        /// <param name="textureBuffer">Encoded texture bytes to write.</param>
        protected override LocalTextureCacheEntry CreateEntry(string filename, byte[] textureBuffer)
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(filename));
            // Opened outside the try so a missing directory still surfaces as DirectoryNotFoundException to the caller's retry.
            FileStream output = new(filename, FileMode.Create, FileAccess.Write);
            try
            {
                using (output)
                {
                    output.Write(textureBuffer, 0, textureBuffer.Length);
                }

                // The stream must be disposed first: the entry reads the file length, which excludes buffered bytes.
                return new LocalTextureCacheEntry(filename);
            }
            catch (System.IO.IOException ioexception)
            {
                Trace.WriteLine(ioexception.Message);
                Trace.WriteLine(ioexception.StackTrace);

                return null;
            }
        }

        /// <summary>
        /// Creates a file for the texture passed.
        /// </summary>
        /// <param name="filename"></param>
        /// <param name="textureBufferFactory">Produces the encoded texture bytes for the file name.</param>
        protected override LocalTextureCacheEntry CreateEntry(string filename, Func<string, byte[]> textureBufferFactory) => CreateEntry(filename, textureBufferFactory(filename));

        /// <summary>
        /// Creates a file for the texture passed.
        /// </summary>
        /// <param name="filename"></param>
        /// <param name="textureBuffer">Encoded texture bytes to write.</param>
        protected override async Task<LocalTextureCacheEntry> CreateEntryAsync(string filename, byte[] textureBuffer)
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(filename));
            // Opened outside the try so a missing directory still surfaces as DirectoryNotFoundException to the caller's retry.
            FileStream output = new(filename, FileMode.Create, FileAccess.Write);
            try
            {
                using (output)
                {
                    await output.WriteAsync(textureBuffer, 0, textureBuffer.Length);
                }

                // The stream must be disposed first: the entry reads the file length, which excludes buffered bytes.
                return new LocalTextureCacheEntry(filename);
            }
            catch (System.IO.IOException ioexception)
            {
                Trace.WriteLine(ioexception.Message);
                Trace.WriteLine(ioexception.StackTrace);

                return null;
            }
        }

        /// <summary>
        /// Creates a file for the texture passed.
        /// </summary>
        /// <param name="filename"></param>
        /// <param name="textureBuffer">Stream of encoded texture bytes to write.</param>
        protected async Task<LocalTextureCacheEntry> CreateEntryAsync(string filename, Stream textureBuffer)
        {
            if (filename is null)
                throw new ArgumentNullException($"{nameof(LocalTextureCache)} create entry passed null filename");

            try
            {
                return await CreateEntryAssumeDirectoryExistsAsync(filename, textureBuffer);
            }
            catch (System.IO.DirectoryNotFoundException)
            {
                //If the directory does not exist then create it and try again
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(filename));
                return await CreateEntryAssumeDirectoryExistsAsync(filename, textureBuffer);
            }
        }

        private async Task<LocalTextureCacheEntry> CreateEntryAssumeDirectoryExistsAsync(string filename,
            Stream textureBuffer)
        {
            // Opened outside the try so a missing directory still surfaces as DirectoryNotFoundException to the caller's retry.
            FileStream output = new(filename, FileMode.Create, FileAccess.Write);
            try
            {
                using (output)
                {
                    await textureBuffer.CopyToAsync(output);
                }

                // The stream must be disposed first: the entry reads the file length, which excludes buffered bytes.
                return new LocalTextureCacheEntry(filename);
            }
            catch (System.IO.IOException ioexception)
            {
                Trace.WriteLine(ioexception.Message);
                Trace.WriteLine(ioexception.StackTrace);

                return null;
            }
        }

        /// <summary>
        /// The entry is being removed from the cache, so delete the file from the cache
        /// </summary>
        protected override bool OnRemoveEntry(LocalTextureCacheEntry entry)
        {
            if (System.IO.File.Exists(entry.Key) == false)
                return true;

            try
            {
                System.IO.File.Delete(entry.Key);
            }
            catch (System.UnauthorizedAccessException except)
            {
                Trace.WriteLine("Could not remove file, access exception: " + entry.Key + "\n" + except.Message, "TextureUse");
                return false;
            }
            catch (System.IO.IOException except)
            {
                Trace.WriteLine("Could not remove file: " + entry.Key + "\n" + except.Message, "TextureUse");
                return false;
            }

            return true;
        }


        /// <summary>
        /// Creates a file for the texture passed.
        /// </summary>
        /// <param name="key">Cache file name.</param>
        /// <param name="value">Stream of encoded texture bytes to write.</param>
        public virtual async Task<bool> AddAsync(string key, Stream value)
        {
            var entry = await CreateEntryAsync(key, value);
            if (entry is null)
                return false;

            return AddEntry(entry);
        }

        /// <summary>
        /// Writes the cache file <paramref name="key"/>, then sets its write time to the server's
        /// <paramref name="serverLastModified"/> when known, so the next conditional request sends that exact date
        /// (<see cref="Viking.Common.ConditionalGet"/>). Returns true when the file was written, including when it
        /// replaced a file already in the cache; false when it could not be written.
        /// </summary>
        public async Task<bool> AddAsync(string key, Stream value, DateTimeOffset? serverLastModified)
        {
            var entry = await CreateEntryAsync(key, value);
            if (entry is null)
                return false;

            Viking.Common.ConditionalGet.StampCacheFile(key, serverLastModified);
            AddEntry(entry);
            return true;
        }
    }
}
