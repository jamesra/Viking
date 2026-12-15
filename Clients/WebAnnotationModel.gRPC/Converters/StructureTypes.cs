using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using WebAnnotationModel.Objects;
using WebAnnotationModel.ServerInterface;
using Viking.AnnotationServiceTypes.gRPC.V1.Protos;
using Viking.AnnotationServiceTypes.Interfaces;
using System.ComponentModel;
using System.Data.Common;
using Microsoft.Extensions.DependencyInjection;

namespace WebAnnotationModel.gRPC.Converters
{ 
    /// <summary>
    /// Builds a new <see cref="StructureTypeObj"/> for a type the client sees for the first time (the GetAll table
    /// load on a cache miss, and the server's echo of a type created through <c>StructureTypeStore.Create</c>).
    /// </summary>
    /// <remarks>
    /// The result mirrors the server, so its DBAction must end as <see cref="DBACTION.NONE"/>: <c>Add</c> queues any
    /// object whose DBAction is not NONE for the next Save. <c>DBAction</c> is assigned last in each initializer
    /// because the Name, Notes and ParentID setters mark the object UPDATE.
    /// </remarks>
    public class StructureTypeServerToClientConverter : IObjectConverter<StructureType, StructureTypeObj>,
        IObjectConverter<IStructureType, StructureTypeObj>
    {
        /// <summary>Converts a proto structure type, copying every field the proto carries, including the optional parent id.</summary>
        public StructureTypeObj Convert(StructureType src)
        {
            StructureTypeObj obj =
                new StructureTypeObj(src.Id)
                {
                    Code = src.Code,
                    Color = (uint)src.Color,
                    Name = src.Name,
                    Notes = src.Notes,
                    ParentID = src.HasParentId ? (long?)src.ParentId : (long?)null,
                    DBAction = DBACTION.NONE,
                };

            obj.SetObsoleteFromServer(src.Obsolete);
            ServerAttributes.Apply(obj.SetAttributes, src.Attributes, "structure type", src.Id);

            return obj;
        }

        /// <summary>
        /// Converts any <see cref="IStructureType"/>; a proto <see cref="StructureType"/> takes the full proto path.
        /// </summary>
        public StructureTypeObj Convert(IStructureType src)
        {
            if (src is StructureType concrete)
                return Convert(concrete);

            StructureTypeObj obj =
                new StructureTypeObj((long)src.ID)
                {
                    Code = src.Code,
                    Color = src.Color,
                    Name = src.Name,
                    Notes = src.Notes,
                    ParentID = src.ParentID,
                    DBAction = DBACTION.NONE,
                };

            ServerAttributes.Apply(obj.SetAttributes, src.Attributes, "structure type", (long)src.ID);

            return obj;
        }
    }

    public class StructureTypeClientToServerConverter : IObjectConverter<StructureTypeObj, StructureType>,
        IObjectConverter<StructureTypeObj, IStructureType>
    {
        public StructureType Convert(StructureTypeObj src)
        {
            StructureType obj =
                new StructureType
                {
                    Id = src.ID,
                    Name = src.Name ?? string.Empty,
                    Notes = src.Notes ?? string.Empty,
                    Code = src.Code ?? string.Empty,
                    Color = src.Color,
                    Attributes = src.Attributes?.ToXml() ?? string.Empty,
                };

            if (src.ParentID.HasValue)
                obj.ParentId = src.ParentID.Value;

            ((IChangeAction)obj).DBAction = src.DBAction;

            return obj;
        }

        IStructureType IObjectConverter<StructureTypeObj, IStructureType>.Convert(StructureTypeObj src)
        {
            return (IStructureType)Convert(src);
        }
    }

    /// <summary>
    /// Copies a server refresh onto a cached structure type without marking it for Save; a queued UPDATE or DELETE stays
    /// queued. Fields the user edited and has not saved yet
    /// (<see cref="AnnotationModelObjBase{SERVER_INTERFACE}.IsLocallyEdited"/>) keep the user's value, as for structures
    /// (decision D-StructureRefreshPendingEdit). Attributes always take the server's value.
    /// </summary>
    public class StructureTypeServerToClientUpdater : IObjectUpdater<StructureTypeObj, StructureType>,
        IObjectUpdater<StructureTypeObj, IStructureType>
    {
        public Task<bool> Update(StructureTypeObj obj, IStructureType update)
        {
            if (update is StructureType proto)
                return Update(obj, proto);
            throw new ArgumentException(
                $"Expected {nameof(StructureType)}, got {update?.GetType().FullName ?? "null"}",
                nameof(update));
        }

        public async Task<bool> Update(StructureTypeObj obj, StructureType update)
        {
            bool updated = false;
            void OnPropertyChanged(object s, PropertyChangedEventArgs e) => updated = true;
            try
            {
                obj.PropertyChanged += OnPropertyChanged; //Record change events so we know if an update occurred.

                obj.ApplyServerValues(() =>
                {
                    if (!obj.IsLocallyEdited(nameof(StructureTypeObj.Code)))
                        obj.Code = update.Code;
                    if (!obj.IsLocallyEdited(nameof(StructureTypeObj.Color)))
                        obj.Color = update.Color;
                    if (!obj.IsLocallyEdited(nameof(StructureTypeObj.Name)))
                        obj.Name = update.Name;
                    if (!obj.IsLocallyEdited(nameof(StructureTypeObj.Notes)))
                        obj.Notes = update.Notes;
                    if (!obj.IsLocallyEdited(nameof(StructureTypeObj.ParentID)))
                        obj.ParentID = update.HasParentId ? (long?)update.ParentId : (long?)null;
                    // Server-only: a delete marks the type obsolete (review q002050).
                    obj.SetObsoleteFromServer(update.Obsolete);
                });
                await obj.SetAttributes(ServerAttributes.Parse(update.Attributes, "structure type", update.Id));
            }
            finally
            {
                obj.PropertyChanged -= OnPropertyChanged;
            }

            return updated;
        } 
    }
}
