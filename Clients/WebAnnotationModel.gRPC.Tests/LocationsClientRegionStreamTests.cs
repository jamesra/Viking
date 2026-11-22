using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Geometry;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Grpc.Net.Client;
using NUnit.Framework;
using Viking.AnnotationServiceTypes.gRPC.V1;
using Viking.AnnotationServiceTypes.gRPC.V1.Protos;
using Viking.AnnotationServiceTypes.Interfaces;
using WebAnnotationModel.ServerInterface;

namespace WebAnnotationModel.gRPC.Tests
{
    /// <summary>
    /// Pins <see cref="LocationsClient.GetAsync(long, Rectangle, double, DateTime?, CancellationToken, Func{ServerUpdate{long, ILocation[]}, Task})"/>
    /// (the region-streaming overload that drives <c>LocationRegionLoader</c>): the request sent to the server,
    /// multi-chunk accumulation with a per-chunk <c>onChunk</c> callback, the "no chunks and no query time" guard,
    /// the client-cancellation bridge from <see cref="RpcException"/> to <see cref="OperationCanceledException"/>,
    /// and the unary fallback when the server has no streaming RPC. The cancellation and fallback tests also cover the
    /// <see cref="AnnotationSet"/> region stream (<see cref="IServerSpatialAnnotationsClient{KEY, SERVER_OBJECT}"/>), which shares that bridge.
    /// Runs without a server: <see cref="AnnotateLocations.AnnotateLocationsClient"/> has a protected parameterless
    /// constructor made for test doubles, so <see cref="FakeAnnotateLocationsClient"/> overrides its two virtual RPC
    /// methods to return canned calls. <see cref="LocationsClient"/> builds that client itself from a
    /// <see cref="GrpcChannel"/>, so the fake is swapped into its private field by reflection after construction
    /// (the channel is never used: <see cref="GrpcChannel.ForAddress(string)"/> does not connect until a call is made,
    /// and the field is replaced before any call happens).
    /// </summary>
    [TestFixture]
    public class LocationsClientRegionStreamTests
    {
        private static readonly Rectangle Bounds = new Rectangle(0, 100, 0, 100);
        private const long Section = 7;
        private const double ScreenPixelSizeInVolume = 2.0;

        /// <summary>Returns an <see cref="IAsyncStreamReader{T}"/> over <paramref name="items"/>, then (if given) faults with <paramref name="fault"/>.</summary>
        private sealed class FakeStreamReader<T> : IAsyncStreamReader<T>
        {
            private readonly Queue<T> _items;
            private readonly Exception _fault;

            public FakeStreamReader(IEnumerable<T> items, Exception fault = null)
            {
                _items = new Queue<T>(items);
                _fault = fault;
            }

            public T Current { get; private set; }

            /// <summary>The token each <see cref="MoveNext"/> call was given, in call order.</summary>
            public List<CancellationToken> MoveNextTokens { get; } = new List<CancellationToken>();

            public Task<bool> MoveNext(CancellationToken cancellationToken)
            {
                MoveNextTokens.Add(cancellationToken);
                if (_items.Count > 0)
                {
                    Current = _items.Dequeue();
                    return Task.FromResult(true);
                }
                return _fault != null ? Task.FromException<bool>(_fault) : Task.FromResult(false);
            }
        }

        /// <summary>A test double for the generated client, built through its protected parameterless constructor.</summary>
        private sealed class FakeAnnotateLocationsClient : AnnotateLocations.AnnotateLocationsClient
        {
            private readonly Func<GetLocationChangesInMosaicRegionRequest, IAsyncStreamReader<LocationRegionChunk>> _stream;
            private readonly Func<GetLocationChangesInMosaicRegionRequest, GetLocationChangesInMosaicRegionResponse> _unary;

            public FakeAnnotateLocationsClient(
                Func<GetLocationChangesInMosaicRegionRequest, IAsyncStreamReader<LocationRegionChunk>> stream,
                Func<GetLocationChangesInMosaicRegionRequest, GetLocationChangesInMosaicRegionResponse> unary = null)
            {
                _stream = stream;
                _unary = unary;
            }

            /// <summary>The token the streaming call was opened with.</summary>
            public CancellationToken StreamCallToken { get; private set; }

            public override AsyncServerStreamingCall<LocationRegionChunk> StreamLocationChangesInMosaicRegion(
                GetLocationChangesInMosaicRegionRequest request, Metadata headers = null, DateTime? deadline = null,
                CancellationToken cancellationToken = default)
            {
                StreamCallToken = cancellationToken;
                return new AsyncServerStreamingCall<LocationRegionChunk>(
                    _stream(request), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => new Metadata(), () => { });
            }

            public override AsyncUnaryCall<GetLocationChangesInMosaicRegionResponse> GetLocationChangesInMosaicRegionAsync(
                GetLocationChangesInMosaicRegionRequest request, Metadata headers = null, DateTime? deadline = null,
                CancellationToken cancellationToken = default) =>
                new AsyncUnaryCall<GetLocationChangesInMosaicRegionResponse>(
                    Task.FromResult(_unary(request)), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => new Metadata(), () => { });
        }

        /// <summary>A test double for the annotation-set region RPCs (structures plus locations per chunk).</summary>
        private sealed class FakeAnnotationRegionClient : AnnotateLocations.AnnotateLocationsClient
        {
            private readonly Func<GetAnnotationsInMosaicRegionRequest, IAsyncStreamReader<AnnotationRegionChunk>> _stream;
            private readonly Func<GetAnnotationsInMosaicRegionRequest, GetAnnotationsInMosaicRegionResponse> _unary;

            public FakeAnnotationRegionClient(
                Func<GetAnnotationsInMosaicRegionRequest, IAsyncStreamReader<AnnotationRegionChunk>> stream,
                Func<GetAnnotationsInMosaicRegionRequest, GetAnnotationsInMosaicRegionResponse> unary = null)
            {
                _stream = stream;
                _unary = unary;
            }

            /// <summary>The token the streaming call was opened with.</summary>
            public CancellationToken StreamCallToken { get; private set; }

            public override AsyncServerStreamingCall<AnnotationRegionChunk> StreamAnnotationsInMosaicRegion(
                GetAnnotationsInMosaicRegionRequest request, Metadata headers = null, DateTime? deadline = null,
                CancellationToken cancellationToken = default)
            {
                StreamCallToken = cancellationToken;
                return new AsyncServerStreamingCall<AnnotationRegionChunk>(
                    _stream(request), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => new Metadata(), () => { });
            }

            public override AsyncUnaryCall<GetAnnotationsInMosaicRegionResponse> GetAnnotationsInMosaicRegionAsync(
                GetAnnotationsInMosaicRegionRequest request, Metadata headers = null, DateTime? deadline = null,
                CancellationToken cancellationToken = default) =>
                new AsyncUnaryCall<GetAnnotationsInMosaicRegionResponse>(
                    Task.FromResult(_unary(request)), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => new Metadata(), () => { });
        }

        /// <summary>
        /// Starts one region stream on a fresh client whose stream yields no chunks and then throws
        /// <c>fault</c>; <c>unaryCalled</c> is set if the client falls back to the unary RPC.
        /// </summary>
        public delegate Task RegionStreamCall(Exception fault, CancellationToken token, Action unaryCalled);

        private static Task CallLocationRegionStream(Exception fault, CancellationToken token, Action unaryCalled) =>
            GetAsync(CreateClient(new FakeAnnotateLocationsClient(
                    _ => new FakeStreamReader<LocationRegionChunk>(Array.Empty<LocationRegionChunk>(), fault),
                    _ => { unaryCalled(); return new GetLocationChangesInMosaicRegionResponse(); })),
                token);

        private static Task CallAnnotationRegionStream(Exception fault, CancellationToken token, Action unaryCalled) =>
            GetAnnotationsAsync(CreateClient(new FakeAnnotationRegionClient(
                    _ => new FakeStreamReader<AnnotationRegionChunk>(Array.Empty<AnnotationRegionChunk>(), fault),
                    _ => { unaryCalled(); return new GetAnnotationsInMosaicRegionResponse(); })),
                token);

        /// <summary>Both region streams share the client-cancellation bridge, so each cancellation test runs against both.</summary>
        private static IEnumerable<TestCaseData> RegionStreams()
        {
            yield return new TestCaseData((RegionStreamCall)CallLocationRegionStream).SetArgDisplayNames("ILocation");
            yield return new TestCaseData((RegionStreamCall)CallAnnotationRegionStream).SetArgDisplayNames("AnnotationSet");
        }

        /// <summary>A <see cref="LocationsClient"/> whose private generated-client field is <paramref name="fake"/>.</summary>
        private static LocationsClient CreateClient(AnnotateLocations.AnnotateLocationsClient fake)
        {
            var client = new LocationsClient(GrpcChannel.ForAddress("http://localhost:1"), null);
            typeof(LocationsClient).GetField("Client", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(client, fake);
            return client;
        }

        private static Task<ServerUpdate<long, ILocation[]>> GetAsync(
            LocationsClient client, CancellationToken token, Func<ServerUpdate<long, ILocation[]>, Task> onChunk = null) =>
            client.GetAsync(Section, Bounds, ScreenPixelSizeInVolume, modifiedAfter: null, token, onChunk);

        private static Task<ServerUpdate<long, AnnotationSet[]>> GetAnnotationsAsync(
            LocationsClient client, CancellationToken token, Func<ServerUpdate<long, AnnotationSet[]>, Task> onChunk = null) =>
            ((IServerSpatialAnnotationsClient<long, AnnotationSet>)client)
                .GetAsync(Section, Bounds, ScreenPixelSizeInVolume, modifiedAfter: null, token, onChunk);

        [Test]
        public async Task MultiChunkStream_SendsTheRegionRequest_AndInvokesOnChunkPerChunk_AndMergesIntoOneResult()
        {
            var firstChunkTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var lastChunkTime = firstChunkTime.AddMinutes(1);

            var firstChunk = new LocationRegionChunk { QueryExecutedTime = Timestamp.FromDateTime(firstChunkTime), IsLast = false };
            firstChunk.Locations.Add(new Location { Id = 1 });
            firstChunk.Locations.Add(new Location { Id = 2 });
            firstChunk.DeletedIds.Add(100);

            var lastChunk = new LocationRegionChunk { QueryExecutedTime = Timestamp.FromDateTime(lastChunkTime), IsLast = true };
            lastChunk.Locations.Add(new Location { Id = 3 });

            GetLocationChangesInMosaicRegionRequest sentRequest = null;
            var client = CreateClient(new FakeAnnotateLocationsClient(
                request =>
                {
                    sentRequest = request;
                    return new FakeStreamReader<LocationRegionChunk>(new[] { firstChunk, lastChunk });
                }));

            var onChunkCalls = new List<ServerUpdate<long, ILocation[]>>();
            var result = await GetAsync(client, CancellationToken.None,
                update => { onChunkCalls.Add(update); return Task.CompletedTask; });

            Assert.That(sentRequest.Z, Is.EqualTo(Section));
            Assert.That(sentRequest.MinRadius, Is.EqualTo(ScreenPixelSizeInVolume));
            Assert.That(sentRequest.Region, Is.EqualTo(Bounds.ToProtoRectangle()), "the mosaic region sent to the server is the queried bounds");

            Assert.That(onChunkCalls, Has.Count.EqualTo(2), "onChunk is awaited once per stream chunk");
            Assert.That(onChunkCalls[0].NewOrUpdated.Select(l => l.ID), Is.EqualTo(new[] { 1L, 2L }),
                "onChunk sees only that chunk's own locations, not the running total");
            Assert.That(onChunkCalls[0].DeletedIDs, Is.EqualTo(new[] { 100L }));
            Assert.That(onChunkCalls[0].QueryTime, Is.EqualTo(firstChunkTime), "onChunk reports that chunk's own query time");
            Assert.That(onChunkCalls[1].NewOrUpdated.Select(l => l.ID), Is.EqualTo(new[] { 3L }));
            Assert.That(onChunkCalls[1].DeletedIDs, Is.Empty);
            Assert.That(onChunkCalls[1].QueryTime, Is.EqualTo(lastChunkTime));

            Assert.That(result.NewOrUpdated.Select(l => l.ID), Is.EqualTo(new[] { 1L, 2L, 3L }),
                "the final return value accumulates every chunk's locations and deleted ids");
            Assert.That(result.DeletedIDs, Is.EqualTo(new[] { 100L }));
            Assert.That(result.QueryTime, Is.EqualTo(lastChunkTime), "the last chunk carrying a query time wins");
        }

        [Test]
        public void EmptyStreamWithNoQueryTime_ThrowsInternal()
        {
            // Neither a chunk flagged IsLast nor any QueryExecutedTime was ever seen: the server never actually
            // ran the query, so the client must refuse rather than return an empty, falsely-successful update.
            var client = CreateClient(new FakeAnnotateLocationsClient(
                _ => new FakeStreamReader<LocationRegionChunk>(Array.Empty<LocationRegionChunk>())));

            var ex = Assert.ThrowsAsync<RpcException>(() => GetAsync(client, CancellationToken.None));

            Assert.That(ex.Status.StatusCode, Is.EqualTo(StatusCode.Internal));
            Assert.That(ex.Status.Detail, Does.Contain("ended without chunks"));
        }

        [Test]
        public async Task LastChunkWithNoQueryTime_StillCompletes_AndQueryTimeFallsBackToNow()
        {
            var onlyChunk = new LocationRegionChunk { IsLast = true };
            onlyChunk.Locations.Add(new Location { Id = 4 });

            var client = CreateClient(new FakeAnnotateLocationsClient(
                _ => new FakeStreamReader<LocationRegionChunk>(new[] { onlyChunk })));

            var beforeCall = DateTime.UtcNow;
            var result = await GetAsync(client, CancellationToken.None);

            Assert.That(result.NewOrUpdated.Select(l => l.ID), Is.EqualTo(new[] { 4L }));
            Assert.That(result.QueryTime, Is.GreaterThanOrEqualTo(beforeCall).And.LessThanOrEqualTo(DateTime.UtcNow),
                "IsLast alone (no QueryExecutedTime) still ends the stream normally, falling back to the current time");
        }

        [TestCaseSource(nameof(RegionStreams))]
        public void StreamCanceledByClient_SurfacesAsOperationCanceledException_NotRpcException(RegionStreamCall call)
        {
            // Grpc.Net.Client surfaces a client-driven cancellation as RpcException(Cancelled), not
            // OperationCanceledException; LocationsClient.IsClientCancel bridges it back for cooperative-cancellation callers.
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var ex = Assert.ThrowsAsync<OperationCanceledException>(() =>
                call(new RpcException(new Status(StatusCode.Cancelled, "client canceled")), cts.Token, () => { }));

            Assert.That(ex, Is.Not.InstanceOf<RpcException>());
            Assert.That(ex.InnerException, Is.Null,
                "the token was already canceled, so ThrowIfCancellationRequested throws first, wrapping nothing");
            Assert.That(ex.CancellationToken, Is.EqualTo(cts.Token));
        }

        [TestCaseSource(nameof(RegionStreams))]
        public void CancelledStatusWithoutLocalCancellation_StillBridgesToOperationCanceledException(RegionStreamCall call)
        {
            // IsClientCancel also fires on a bare StatusCode.Cancelled from the server/peer, even when the
            // caller's own token was never canceled. A live token rather than CancellationToken.None, so the
            // exception can be seen to carry the caller's token and not the default one.
            using var cts = new CancellationTokenSource();
            var cancelled = new RpcException(new Status(StatusCode.Cancelled, "canceled upstream"));

            var ex = Assert.ThrowsAsync<OperationCanceledException>(() => call(cancelled, cts.Token, () => { }));

            Assert.That(ex, Is.Not.InstanceOf<RpcException>());
            Assert.That(ex.InnerException, Is.SameAs(cancelled),
                "the token itself was never canceled, so the wrap comes from the explicit throw, carrying the RpcException");
            Assert.That(ex.Message, Is.EqualTo("gRPC call canceled by the client"));
            Assert.That(ex.CancellationToken, Is.EqualTo(cts.Token));
        }

        [Test]
        public async Task CallersToken_ReachesTheStreamCall_AndEveryRead()
        {
            // Pan/zoom cancels this token mid-stream; that stops the RPC only if the call and its reads hold it.
            using var cts = new CancellationTokenSource();
            var reader = new FakeStreamReader<LocationRegionChunk>(new[] { new LocationRegionChunk { IsLast = true } });
            var fake = new FakeAnnotateLocationsClient(_ => reader);

            await GetAsync(CreateClient(fake), cts.Token);

            Assert.That(fake.StreamCallToken, Is.EqualTo(cts.Token), "the streaming call is opened with the caller's token");
            Assert.That(reader.MoveNextTokens, Is.EqualTo(new[] { cts.Token, cts.Token }),
                "both reads (the chunk, then the end of the stream) carry the caller's token");
        }

        [Test]
        public async Task AnnotationSet_CallersToken_ReachesTheStreamCall_AndEveryRead()
        {
            using var cts = new CancellationTokenSource();
            var reader = new FakeStreamReader<AnnotationRegionChunk>(new[] { new AnnotationRegionChunk { IsLast = true } });
            var fake = new FakeAnnotationRegionClient(_ => reader);

            await GetAnnotationsAsync(CreateClient(fake), cts.Token);

            Assert.That(fake.StreamCallToken, Is.EqualTo(cts.Token), "the streaming call is opened with the caller's token");
            Assert.That(reader.MoveNextTokens, Is.EqualTo(new[] { cts.Token, cts.Token }),
                "both reads (the chunk, then the end of the stream) carry the caller's token");
        }

        [TestCaseSource(nameof(RegionStreams))]
        public void OtherRpcFailureWithCanceledToken_BridgesToOperationCanceledException(RegionStreamCall call)
        {
            // A canceled token makes any RpcException a client cancel, whatever its status.
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            Assert.ThrowsAsync<OperationCanceledException>(() =>
                call(new RpcException(new Status(StatusCode.Unavailable, "connection dropped")), cts.Token, () => { }));
        }

        [TestCaseSource(nameof(RegionStreams))]
        public void OtherRpcFailureWithoutCancellation_PropagatesUnchanged(RegionStreamCall call)
        {
            var unavailable = new RpcException(new Status(StatusCode.Unavailable, "connection dropped"));

            var ex = Assert.ThrowsAsync<RpcException>(() => call(unavailable, CancellationToken.None, () => { }));

            Assert.That(ex, Is.SameAs(unavailable));
        }

        [TestCaseSource(nameof(RegionStreams))]
        public void UnimplementedWithCanceledToken_IsACancel_NotAUnaryFallback(RegionStreamCall call)
        {
            // The cancellation bridge is checked before the Unimplemented fallback, so a canceled caller
            // never starts the unary RPC.
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var unaryCalled = false;

            Assert.ThrowsAsync<OperationCanceledException>(() =>
                call(new RpcException(new Status(StatusCode.Unimplemented, "server predates streaming")), cts.Token,
                    () => unaryCalled = true));

            Assert.That(unaryCalled, Is.False);
        }

        [TestCaseSource(nameof(RegionStreams))]
        public void OperationCanceledExceptionFromStream_PropagatesUnchanged(RegionStreamCall call)
        {
            // The stream itself (not an RpcException) can throw OperationCanceledException directly; the method
            // rethrows it as-is rather than catching and re-wrapping it.
            var original = new OperationCanceledException("canceled by the transport");

            var ex = Assert.ThrowsAsync<OperationCanceledException>(() => call(original, CancellationToken.None, () => { }));

            Assert.That(ex, Is.SameAs(original));
        }

        [Test]
        public async Task AnnotationSet_MultiChunkStream_SendsTheRegionRequest_AndInvokesOnChunkPerChunk_AndMergesPartials()
        {
            var firstChunkTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var lastChunkTime = firstChunkTime.AddMinutes(1);

            var firstChunk = new AnnotationRegionChunk
            {
                QueryExecutedTime = Timestamp.FromDateTime(firstChunkTime),
                Partial = new AnnotationSet()
            };
            firstChunk.Partial.Locations.Add(new Location { Id = 1 });
            firstChunk.Partial.Structures.Add(new Structure { Id = 10 });
            firstChunk.DeletedIds.Add(100);

            var middleChunk = new AnnotationRegionChunk { Partial = new AnnotationSet() };
            middleChunk.Partial.Locations.Add(new Location { Id = 2 });

            var lastChunk = new AnnotationRegionChunk { QueryExecutedTime = Timestamp.FromDateTime(lastChunkTime), IsLast = true };
            lastChunk.DeletedIds.Add(200);

            GetAnnotationsInMosaicRegionRequest sentRequest = null;
            var client = CreateClient(new FakeAnnotationRegionClient(
                request =>
                {
                    sentRequest = request;
                    return new FakeStreamReader<AnnotationRegionChunk>(new[] { firstChunk, middleChunk, lastChunk });
                }));

            var onChunkCalls = new List<ServerUpdate<long, AnnotationSet[]>>();
            var result = await GetAnnotationsAsync(client, CancellationToken.None,
                update => { onChunkCalls.Add(update); return Task.CompletedTask; });

            Assert.That(sentRequest.Z, Is.EqualTo(Section));
            Assert.That(sentRequest.MinRadius, Is.EqualTo(ScreenPixelSizeInVolume));
            Assert.That(sentRequest.Region, Is.EqualTo(Bounds.ToProtoRectangle()));

            Assert.That(onChunkCalls, Has.Count.EqualTo(3), "onChunk is awaited once per stream chunk");
            Assert.That(onChunkCalls[0].NewOrUpdated.Single(), Is.SameAs(firstChunk.Partial), "onChunk sees only that chunk's own partial set");
            Assert.That(onChunkCalls[0].DeletedIDs, Is.EqualTo(new[] { 100L }));
            Assert.That(onChunkCalls[0].QueryTime, Is.EqualTo(firstChunkTime));
            Assert.That(onChunkCalls[1].NewOrUpdated.Single(), Is.SameAs(middleChunk.Partial));
            Assert.That(onChunkCalls[1].QueryTime, Is.EqualTo(firstChunkTime), "a chunk without a query time reports the latest one seen");
            Assert.That(onChunkCalls[2].NewOrUpdated.Single().Locations, Is.Empty, "a chunk with no partial set reports an empty one");
            Assert.That(onChunkCalls[2].DeletedIDs, Is.EqualTo(new[] { 200L }));

            var merged = result.NewOrUpdated.Single();
            Assert.That(merged.Locations.Select(l => l.Id), Is.EqualTo(new[] { 1L, 2L }), "the result merges every chunk's locations");
            Assert.That(merged.Structures.Select(s => s.Id), Is.EqualTo(new[] { 10L }), "the result merges every chunk's structures");
            Assert.That(result.DeletedIDs, Is.EqualTo(new[] { 100L, 200L }));
            Assert.That(result.QueryTime, Is.EqualTo(lastChunkTime));
        }

        [Test]
        public void AnnotationSet_EmptyStreamWithNoQueryTime_ThrowsInternal()
        {
            var client = CreateClient(new FakeAnnotationRegionClient(
                _ => new FakeStreamReader<AnnotationRegionChunk>(Array.Empty<AnnotationRegionChunk>())));

            var ex = Assert.ThrowsAsync<RpcException>(() => GetAnnotationsAsync(client, CancellationToken.None));

            Assert.That(ex.Status.StatusCode, Is.EqualTo(StatusCode.Internal));
            Assert.That(ex.Status.Detail, Does.Contain("ended without chunks"));
        }

        [Test]
        public async Task AnnotationSet_LastChunkWithNoQueryTime_StillCompletes_AndQueryTimeFallsBackToNow()
        {
            var onlyChunk = new AnnotationRegionChunk { IsLast = true, Partial = new AnnotationSet() };
            onlyChunk.Partial.Locations.Add(new Location { Id = 4 });

            var client = CreateClient(new FakeAnnotationRegionClient(
                _ => new FakeStreamReader<AnnotationRegionChunk>(new[] { onlyChunk })));

            var beforeCall = DateTime.UtcNow;
            var result = await GetAnnotationsAsync(client, CancellationToken.None);

            Assert.That(result.NewOrUpdated.Single().Locations.Select(l => l.Id), Is.EqualTo(new[] { 4L }));
            Assert.That(result.QueryTime, Is.GreaterThanOrEqualTo(beforeCall).And.LessThanOrEqualTo(DateTime.UtcNow));
        }

        [Test]
        public async Task AnnotationSet_UnimplementedStreamingRpc_FallsBackToUnaryRpc_AndStillInvokesOnChunkOnce()
        {
            var queryTime = new DateTime(2026, 2, 2, 0, 0, 0, DateTimeKind.Utc);
            var unaryResponse = new GetAnnotationsInMosaicRegionResponse
            {
                QueryExecutedTime = Timestamp.FromDateTime(queryTime),
                Result = new AnnotationSet()
            };
            unaryResponse.Result.Locations.Add(new Location { Id = 9 });
            unaryResponse.Result.Structures.Add(new Structure { Id = 90 });
            unaryResponse.DeletedIds.Add(55);

            var client = CreateClient(new FakeAnnotationRegionClient(
                _ => new FakeStreamReader<AnnotationRegionChunk>(Array.Empty<AnnotationRegionChunk>(),
                    new RpcException(new Status(StatusCode.Unimplemented, "server predates streaming"))),
                _ => unaryResponse));

            var onChunkCalls = new List<ServerUpdate<long, AnnotationSet[]>>();
            var result = await GetAnnotationsAsync(client, CancellationToken.None,
                update => { onChunkCalls.Add(update); return Task.CompletedTask; });

            Assert.That(onChunkCalls, Has.Count.EqualTo(1), "the unary fallback still reports through onChunk, exactly once");
            Assert.That(onChunkCalls[0].NewOrUpdated.Single(), Is.SameAs(unaryResponse.Result));
            Assert.That(result.NewOrUpdated.Single().Locations.Select(l => l.Id), Is.EqualTo(new[] { 9L }));
            Assert.That(result.NewOrUpdated.Single().Structures.Select(s => s.Id), Is.EqualTo(new[] { 90L }));
            Assert.That(result.DeletedIDs, Is.EqualTo(new[] { 55L }));
            Assert.That(result.QueryTime, Is.EqualTo(queryTime));
        }

        [Test]
        public async Task UnimplementedStreamingRpc_FallsBackToUnaryRpc_AndStillInvokesOnChunkOnce()
        {
            var queryTime = new DateTime(2026, 2, 2, 0, 0, 0, DateTimeKind.Utc);
            var unaryResponse = new GetLocationChangesInMosaicRegionResponse { QueryExecutedTime = Timestamp.FromDateTime(queryTime) };
            unaryResponse.Results.Add(new Location { Id = 9 });
            unaryResponse.DeletedIds.Add(55);

            var client = CreateClient(new FakeAnnotateLocationsClient(
                _ => new FakeStreamReader<LocationRegionChunk>(Array.Empty<LocationRegionChunk>(),
                    new RpcException(new Status(StatusCode.Unimplemented, "server predates streaming"))),
                _ => unaryResponse));

            var onChunkCalls = new List<ServerUpdate<long, ILocation[]>>();
            var result = await GetAsync(client, CancellationToken.None,
                update => { onChunkCalls.Add(update); return Task.CompletedTask; });

            Assert.That(onChunkCalls, Has.Count.EqualTo(1), "the unary fallback still reports through onChunk, exactly once");
            Assert.That(onChunkCalls[0].NewOrUpdated.Select(l => l.ID), Is.EqualTo(new[] { 9L }));
            Assert.That(result.NewOrUpdated.Select(l => l.ID), Is.EqualTo(new[] { 9L }));
            Assert.That(result.DeletedIDs, Is.EqualTo(new[] { 55L }));
            Assert.That(result.QueryTime, Is.EqualTo(queryTime));
        }
    }
}
