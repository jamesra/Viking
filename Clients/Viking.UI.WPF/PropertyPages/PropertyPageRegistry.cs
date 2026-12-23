using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Viking.Common;

namespace Viking.UI.WPF.PropertyPages
{
    /// <summary>
    /// Property pages by target: those in this library plus those in the target's own assembly, so an application can
    /// keep the pages for its own objects beside them.
    /// </summary>
    internal static class PropertyPageRegistry
    {
        private static readonly ConcurrentDictionary<Assembly, IReadOnlyList<PropertyPageDescriptor>> _descriptors = new();

        private static IReadOnlyList<PropertyPageDescriptor> LoadDescriptors(Assembly assembly)
        {
            List<PropertyPageDescriptor> descriptorList = [];

            foreach (Type type in LoadableTypes(assembly))
            {
                if (!typeof(IPropertyPageView).IsAssignableFrom(type))
                {
                    continue;
                }

                if (type.IsAbstract)
                {
                    continue;
                }

                foreach (PropertyPageAttribute attribute in type.GetCustomAttributes<PropertyPageAttribute>())
                {
                    descriptorList.Add(new PropertyPageDescriptor(type, attribute));
                }
            }

            return descriptorList;
        }

        /// <summary>The types that load; an application assembly may reference an optional one that is missing.</summary>
        private static IEnumerable<Type> LoadableTypes(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                return ex.Types.Where(t => t != null);
            }
        }

        public static IEnumerable<PropertyPageDescriptor> GetPagesFor(object target)
        {
            if (target is null)
            {
                return [];
            }

            Type targetRuntimeType = target.GetType();

            return new[] { typeof(PropertyPageRegistry).Assembly, targetRuntimeType.Assembly }
                .Distinct()
                .SelectMany(a => _descriptors.GetOrAdd(a, LoadDescriptors))
                .Where(d =>
                {
                    Type pageTarget = d.TargetType;
                    return pageTarget != null && pageTarget.IsAssignableFrom(targetRuntimeType);
                })
                .OrderBy(d => d.Priority)
                .ThenBy(d => d.PageType.FullName, StringComparer.Ordinal);
        }
    }
}

