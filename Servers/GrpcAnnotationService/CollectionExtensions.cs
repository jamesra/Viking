using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace gRPCAnnotationService
{
    /// <summary>
    /// Extension form of <see cref="CollectionExtensions{T}.Chunk"/> for the <c>long</c> ID arrays the
    /// gRPC annotation services pass to EF <c>Contains</c> queries.
    /// </summary>
    public static class LongKeyExtensions
    {
        /// <summary>
        /// IDs per <c>Contains</c> query: SQL Server allows 2100 parameters per request, and 2000 leaves room for the
        /// query's other parameters.
        /// </summary>
        public const int DefaultChunkSize = 2000;

        /// <summary>
        /// Same as <see cref="CollectionExtensions{T}.Chunk"/>, including its buffer-reuse contract.
        /// Called with no size argument, this binds here rather than to <c>Enumerable.Chunk</c>, which has no default size.
        /// </summary>
        public static IEnumerable<long[]> Chunk(this long[] input, int Chunksize = LongKeyExtensions.DefaultChunkSize)
        {
            return CollectionExtensions<long>.Chunk(input, Chunksize);
        }

        /// <summary>
        /// Drops repeated IDs, then chunks as <see cref="CollectionExtensions{T}.Chunk"/> does (same buffer-reuse contract).
        /// Use for client-supplied ID lists: a repeat that falls in two chunks would return its row twice,
        /// and the services' <c>ToDictionary(Id)</c> link attachment then throws on the duplicate key.
        /// </summary>
        /// <param name="ids">IDs in request order; the first occurrence of each is kept.</param>
        /// <param name="Chunksize">Maximum IDs per chunk; must be positive.</param>
        /// <returns>Chunks whose concatenation is <c>ids.Distinct()</c>; one empty chunk for empty input.</returns>
        public static IEnumerable<long[]> DistinctChunk(this IEnumerable<long> ids, int Chunksize = LongKeyExtensions.DefaultChunkSize)
        {
            return CollectionExtensions<long>.Chunk(ids.Distinct().ToArray(), Chunksize);
        }
    }

    /// <summary>
    /// Array chunking for the gRPC annotation services; see <see cref="Chunk"/>.
    /// </summary>
    /// <typeparam name="T">Element type of the array being split.</typeparam>
    public static class CollectionExtensions<T>
    {
        /// <summary>
        /// Splits ID lists so SQL IN / Contains stays under the parameter limit. Default <see cref="LongKeyExtensions.DefaultChunkSize"/>.
        /// </summary>
        /// <param name="input">Array to split. Not modified.</param>
        /// <param name="ChunkSize">Maximum elements per chunk; must be positive.</param>
        /// <returns>
        /// <paramref name="input"/> itself when it fits in one chunk (so empty input yields one empty chunk);
        /// otherwise full chunks of <paramref name="ChunkSize"/> followed by one shorter remainder if needed.
        /// </returns>
        /// <remarks>
        /// Full-size chunks share one buffer that is overwritten on the next iteration, so callers must
        /// finish using each chunk (for example, run its query with <c>ToListAsync</c>) before advancing,
        /// and must copy a chunk they need to keep. Pinned by <c>CollectionExtensionsChunkTests</c>.
        /// </remarks>
        public static IEnumerable<T[]> Chunk(T[] input, int ChunkSize = LongKeyExtensions.DefaultChunkSize)
        { 
            if (input.Length <= ChunkSize)
            { 
                yield return input;
                yield break;
            }

            int remaining_length = input.Length;
            int iStart = 0;
            T[] chunk = new T[ChunkSize]; //Most chunks are the same size, so allocate a chunk size array first
            while (remaining_length > 0)
            { 
                int chunk_length = remaining_length > ChunkSize ? ChunkSize : remaining_length;
                
                //Reallocate T[] if it does not match the chunk length
                if(chunk_length != chunk.Length)
                {
                    chunk = new T[chunk_length];
                }

                Array.Copy(input, iStart, chunk, 0, chunk_length);

                yield return chunk;
                iStart += chunk_length;
                remaining_length -= chunk_length;
            }

            yield break;
        }
    }
}
