/******************************************************************************
 * Viking is Open Source under a Creative Commons License:
 * Attribution-NonCommercial-ShareAlike
 * http://creativecommons.org/licenses/by-nc-sa/3.0/legalcode
 * 
 * The reference to use for attribution is 
 * Anderson JR, et al 2010
 * The Viking viewer for connectomics: scalable multi-user annotation and
 * summarization of large volume data sets.
 * J Microscopy: [doi: 10.1111/j.1365-2818.2010.03402.x]
 * 
 * Summary: 
 * 1. You can use or change Viking any way you like 
 * 2. ... for non-commercial purposes.
 * 3. ... as long as you attibute the original development 
 * 4. ... you share your developments with us
 * 5. ... you distribute any derivative works under the same license provisions
 *  
 *****************************************************************************/

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace Viking.Common
{
    /// <summary>
    /// A cache which prioritizes entries based upon last access time. 
    /// Users can call checkpoint which will call OnFailedCheckpoint for all entries not accessed since the last checkpoint
    /// </summary>
    /// <typeparam name="KEY">Key used to retrieve entries</typeparam>
    /// <typeparam name="CACHEENTRY">Data type of stores entries, derived from CacheEntry template</typeparam>
    /// <typeparam name="ADDTYPE">Type which is added to cache</typeparam>
    /// <typeparam name="FETCHTYPE">Type returned from cache</typeparam>
    public abstract class TimeQueueCache<KEY, CACHEENTRY, ADDTYPE, FETCHTYPE>
        where CACHEENTRY : CacheEntry<KEY>
        where FETCHTYPE : class
    {
        //        static public long MaxCacheSize = 17179869184;// = 2 << 34;
        /// <summary>
        /// Limit on the summed entry sizes, in the unit each subclass's entries report (bytes for tile and texture caches,
        /// a count for section caches); subclasses set their own. The default, 2 &lt;&lt; 23, is 16 Mi units.
        /// </summary>
        public Int64 MaxCacheSize = 2 << 23;

        protected Int64 TotalCacheSize = 0;

        /// <summary>Sum of the sizes of the cached entries, in the cache's size units.</summary>
        public Int64 CachedSize => System.Threading.Interlocked.Read(ref TotalCacheSize);

        /// <summary>
        /// Resets the cache total to the sum of the current entry sizes. For caches that change <see cref="CacheEntry{KEY}.Size"/>
        /// after an entry is added, which the running total does not track. Returns the new total.
        /// </summary>
        /// <remarks>An add or remove during the recount can leave the total briefly off; the next recount corrects it.</remarks>
        protected Int64 RecountCacheSize()
        {
            Int64 total = 0;
            foreach (CACHEENTRY entry in dictEntries.Values)
                total += System.Threading.Interlocked.Read(ref entry.Size);

            System.Threading.Interlocked.Exchange(ref TotalCacheSize, total);
            return total;
        }

        protected ConcurrentDictionary<KEY, CACHEENTRY> dictEntries = new();

        protected abstract FETCHTYPE Fetch(CACHEENTRY key);

        /// <summary>
        /// The derived object should create a cache entry for the key/value pair.
        /// May return null if the entry cannot be created or if they derived object will update the cahce itself later,,
        /// perhaps if waiting for an asynch operation to complete
        /// </summary>
        /// <param name="key"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        protected abstract CACHEENTRY CreateEntry(KEY key, ADDTYPE value);

        protected abstract CACHEENTRY CreateEntry(KEY key, Func<KEY, ADDTYPE> valueFactory);

        protected abstract Task<CACHEENTRY> CreateEntryAsync(KEY key, ADDTYPE value);

        /// <summary>
        /// Retrieve an entry from the cache
        /// </summary>
        /// <param name="key"></param>
        /// <returns></returns>
        public FETCHTYPE Fetch(KEY key)
        {
            bool success = dictEntries.TryGetValue(key, out var entry);
            if (success == false)
                return default;

            //Record the fact that someone asked for this tile
            entry.WasUsedSinceLastCheckpoint = true;
            entry.LastAccessed = DateTime.UtcNow;

            //Call implementing class in case they need to track or modify returned value
            return Fetch(entry);
            /*
            if(value != null)
            {
                //Update the cache entry
                dictEntries[key] = entry; 
            }
             */

        }

        public bool TryGetValue(KEY key, out FETCHTYPE output)
        {
            output = default;

            bool success = dictEntries.TryGetValue(key, out var entry);
            if (success == false)
                return false;

            //Record the fact that someone asked for this tile
            entry.WasUsedSinceLastCheckpoint = true;
            entry.LastAccessed = DateTime.UtcNow;

            output = Fetch(entry);

            return output is not null;
        }

        /// <summary>
        /// Returns true if the cache contains the key at the time of calling. 
        /// The cache is concurrent so the result may change with later calls
        /// </summary>
        /// <param name="key"></param>
        /// <returns></returns>
        public bool ContainsKey(KEY key) => dictEntries.ContainsKey(key);

        /// <summary>
        /// Creates a file for the texture passed.
        /// </summary>
        /// <param name="key"></param>
        /// <param name="value"></param>
        public virtual bool Add(KEY key, ADDTYPE value)
        {
            CACHEENTRY entry = CreateEntry(key, value);
            if (entry is null)
                return false;

            return AddEntry(entry);
        }

        /// <summary>
        /// Creates a file for the texture passed.
        /// </summary>
        /// <param name="key"></param>
        /// <param name="value"></param>
        public virtual async Task<bool> AddAsync(KEY key, ADDTYPE value)
        {
            var entry = await CreateEntryAsync(key, value);
            if (entry is null)
                return false;

            return AddEntry(entry);
        }

        /// <summary>
        /// Return the cache entry for the key or create a new entry for the key if it does not exist
        /// </summary>
        /// <param name="key"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        public virtual FETCHTYPE GetOrAdd(KEY key, ADDTYPE value)
        {
            //Check before we create an entry...
            bool found = dictEntries.TryGetValue(key, out var dictEntry);
            if (found)
            {
                return Fetch(dictEntry);
            }

            //OK, try to create an entry and add it
            CACHEENTRY entry = CreateEntry(key, value);
            dictEntry = dictEntries.GetOrAdd(key, entry);

            if (object.ReferenceEquals(dictEntry, entry))
            {
                ChangeCacheSize(entry.Size);
            }
            else
            {
                entry?.Dispose();
            }

            return Fetch(dictEntry);
        }

        /// <summary>
        /// Return the cache entry for the key or create a new entry for the key if it does not exist
        /// </summary>
        /// <param name="key"></param>
        /// <param name="newEntryGenerator"></param>
        /// <returns></returns>
        public virtual FETCHTYPE GetOrAdd(KEY key, Func<KEY, ADDTYPE> newEntryGenerator)
        {
            //Check before we create an entry...
            bool found = dictEntries.TryGetValue(key, out var dictEntry);
            if (found)
            {
                return Fetch(dictEntry);
            }

            //OK, try to create an entry and add it
            CACHEENTRY entry = CreateEntry(key, newEntryGenerator(key));
            dictEntry = dictEntries.GetOrAdd(key, entry);

            if (object.ReferenceEquals(dictEntry, entry))
            {
                ChangeCacheSize(entry.Size);
            }
            else
            {
                entry?.Dispose();
            }

            return Fetch(dictEntry);
        }

        /// <summary>
        /// Remove the entry from the cache and dispose it. Matches <see cref="RemoveEntry"/>: the entry leaves the
        /// dictionary, then <see cref="OnRemoveEntry"/> runs, then <see cref="IDisposable.Dispose"/>. Callers must not
        /// keep using the removed entry.
        /// </summary>
        /// <param name="key"></param>
        /// <returns>False when the key was absent; otherwise the value of <see cref="OnRemoveEntry"/>.</returns>
        public bool Remove(KEY key)
        {
            bool removed = dictEntries.TryRemove(key, out var value);
            if (removed)
            {
                long size = value.Size;
                ChangeCacheSize(-size);

                bool cleaned = OnRemoveEntry(value);
                value.Dispose();
                return cleaned;
            }

            return removed;
        }

        /// <summary>
        /// This can be called by derived classes if they want to use asynch operations and wan't to delay adding an entry to 
        /// the cache after thier CreateEntry method is called.  I
        /// </summary>
        /// <param name="entry"></param>
        protected bool AddEntry(CACHEENTRY entry)
        {
            bool success = dictEntries.TryAdd(entry.Key, entry);

            if (success)
            {
                ChangeCacheSize(entry.Size);
            }

            return success;
        }



        private void ChangeCacheSize(Int64 amount)
        {
            Int64 cacheSize;
            Int64 readcacheSize;

            do
            {
                cacheSize = this.TotalCacheSize;
                readcacheSize = System.Threading.Interlocked.CompareExchange(ref this.TotalCacheSize, cacheSize + amount, cacheSize);
            }
            while (readcacheSize != cacheSize);


        }

        /// <summary>
        /// 0 when no cleaner is running. CompareExchange so two callers cannot start two cleaners.
        /// </summary>
        private int cleaningGate;

        /// <summary>
        /// This should be called periodically to reduce the disk footprint
        /// </summary>
        public void ReduceCacheFootprint(object state)
        {
            if (TotalCacheSize <= MaxCacheSize)
                return;

            if (System.Threading.Interlocked.CompareExchange(ref cleaningGate, 1, 0) != 0)
                return;

            Task.Run(() =>
            {
                try
                {
                    ReduceCacheFootprintAsync(state).GetAwaiter().GetResult();
                }
                finally
                {
                    System.Threading.Interlocked.Exchange(ref cleaningGate, 0);
                }
            });
        }

        private async Task ReduceCacheFootprintAsync(object state)
        {
            int RemoveCount = 0;
            int LostCount = 0;
            long FreedCount = 0;
            if (dictEntries.IsEmpty)
                return;

            List<CACHEENTRY> listEntries = [.. dictEntries.Values];
            listEntries.Sort();

            while (TotalCacheSize > MaxCacheSize)
            {
                if (listEntries.Count == 0)
                    return;

                CACHEENTRY entry = listEntries[0];
                //Debug.Assert(dictEntries.ContainsKey(entry.Key));
                if (dictEntries.ContainsKey(entry.Key) == false)
                {
                    LostCount++;
                }
                else if (entry.WasUsedSinceLastCheckpoint == false)
                {
                    FreedCount += entry.Size;
                    RemoveEntry(entry);
                    RemoveCount++;
                }

                listEntries.RemoveAt(0);
            }

            if (RemoveCount > 0 || LostCount > 0)
            {
                Trace.WriteLine(this.GetType().ToString() + " reduce cache size", "Cache");
                Trace.WriteLine("\tLost    " + LostCount.ToString() + " entries");
                Trace.WriteLine("\tRemoved " + RemoveCount.ToString() + " entries");
                Trace.WriteLine("\tFreed   " + FreedCount.ToString() + " bytes");
            }
        }

        /// <summary>
        /// Perform a checkpoint.  Call OnCheckpointFailed on each entry that does not pass
        /// </summary>
        public void Checkpoint()
        {
            CACHEENTRY[] EntryListCopy = [.. dictEntries.Values];

            int FailCount = 0;

            //Walk the list and remove all entries who have not been accessed since the last checkpoint

            for (int iEntry = 0; iEntry < EntryListCopy.Length; iEntry++)
            {
                CACHEENTRY entry = EntryListCopy[iEntry];
                if (entry is null)
                    continue;

                if (entry is null)
                    continue;

                if (entry.WasUsedSinceLastCheckpoint)
                {
                    entry.WasUsedSinceLastCheckpoint = false;
                }
                else if (false == entry.CheckpointExempt)
                {
                    //Give derived classes a chance to handle this how they see fit
                    OnCheckpointFailed(entry);
                    FailCount++;
                }

            }

            if (FailCount > 0)
                Trace.WriteLine(this.GetType().ToString() + " " + FailCount.ToString() + " entries failed checkpoint", "Cache");

            EntryListCopy = null;
        }


        /// <summary>
        /// Remove an entry from the cache, does not lock
        /// </summary>
        /// <param name="entry"></param>
        protected void RemoveEntry(CACHEENTRY entry)
        {
            long size = 0;
            bool CanRemoveEntry = true;
            if (entry != null)
            {
                size = entry.Size;
                CanRemoveEntry = OnRemoveEntry(entry);
            }

            if (CanRemoveEntry)
            {
                bool success = dictEntries.TryRemove(entry.Key, out entry);
                if (success)
                {
                    entry.Dispose();
                    entry = null;

                    ChangeCacheSize(-size);
                    //TotalCacheSize -= size;
                }
            }
        }


        /// <summary>
        /// Called by RemoveEntry when the cache wants to remove an entry.
        /// Derived classes can override to cleanup
        /// Returns true if the entry was successfully cleaned up, otherwise false
        /// </summary>
        /// <param name="entry"></param>
        protected virtual bool OnRemoveEntry(CACHEENTRY entry) => true;

        /// <summary>
        /// Default implementation removes an entry which has not been used since the last checkpoint
        /// </summary>
        /// <param name="entry"></param>
        protected virtual void OnCheckpointFailed(CACHEENTRY entry) => RemoveEntry(entry);
    }
}
