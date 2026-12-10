using Geometry;
using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace WebAnnotationModel
{
    public static class Extensions
    {
        public static AnnotationService.Types.BoundingRectangle ToBoundingRectangle(this Rectangle rect) => new AnnotationService.Types.BoundingRectangle() { XMin = rect.Left, XMax = rect.Right, YMin = rect.Bottom, YMax = rect.Top };

        public static Rectangle ToRectangle(this AnnotationService.Types.BoundingRectangle bbox) => new Rectangle(bbox.XMin, bbox.XMax, bbox.YMin, bbox.YMax);

        /// <summary>
        /// A helper function to raise events on the UI thread if needed. 
        /// From: https://stackoverflow.com/questions/1698889/raise-events-in-net-on-the-main-ui-thread
        /// </summary>
        /// <param name="theEvent"></param>
        /// <param name="args"></param>
        public static void RaiseEventOnUIThread(this Delegate theEvent, object[] args)
        {
            if (theEvent is null)
                return;

            foreach (Delegate d in theEvent.GetInvocationList())
            {
                if (d.Target is ISynchronizeInvoke syncer)
                {
                    syncer.BeginInvoke(d, args);  // cleanup omitted
                }
                else
                {
                    d.DynamicInvoke(args);
                }
            }
        }

        /// <summary>Raises a PropertyChanged handler with the (sender, args) pair its signature requires.</summary>
        public static void RaiseEventOnUIThread(this PropertyChangedEventHandler theEvent, object sender, PropertyChangedEventArgs args) => theEvent.RaiseEventOnUIThread([sender, args]);
    }


    public static class AttributeExtensions
    {
        /// <summary>
        /// Remove tag if it is in the attribute list or add tag if it is not
        /// </summary>
        /// <param name="listAttributes"></param>
        /// <param name="tag"></param>
        /// <param name="value"></param>
        /// <returns>True if the tag exists in the attributes after the function has completed.</returns>
        public static bool ToggleAttribute(this List<WebAnnotationModel.ObjAttribute> listAttributes, string tag, string value = null)
        {
            if (listAttributes.Contains(tag))
            {
                listAttributes.RemoveAll(tag);
                return false;
            }
            else
            {
                ObjAttribute attrib = new(tag, value);
                listAttributes.Add(attrib);
                return true;
            }
        }

        /// <summary>
        /// Moves <paramref name="tag"/> one step along <paramref name="values"/>: no tag becomes the first value, each value
        /// the next, and the last value removes the tag. A value not in the list (a tag set before the list existed, or by
        /// another hotkey) counts as no value, so it becomes the first value. Matching ignores case. <paramref name="owner"/> is
        /// recorded as who set the new value.
        /// </summary>
        /// <returns>The tag's value afterwards; null when the tag was removed.</returns>
        public static string CycleAttribute(this List<WebAnnotationModel.ObjAttribute> listAttributes, string tag, IReadOnlyList<string> values, string owner)
        {
            if (values is null || values.Count == 0)
                throw new ArgumentException("A cycling tag needs at least one value.", nameof(values));

            ObjAttribute current = listAttributes.Find(a => a.Name == tag);
            int index = -1;
            if (current is not null && current.Value is not null)
            {
                for (int i = 0; i < values.Count; i++)
                {
                    if (string.Equals(values[i], current.Value.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        index = i;
                        break;
                    }
                }
            }

            listAttributes.RemoveAll(tag);
            if (current is not null && index == values.Count - 1)
                return null;

            string next = values[index + 1];
            listAttributes.Add(new ObjAttribute(tag, next) { Owner = owner });
            return next;
        }

        /// <summary>The values of a semicolon delimited list (a <c>Values</c> setting), trimmed, without blanks.</summary>
        public static string[] ParseValueList(string values) =>
            values is null ? [] : Array.FindAll(Array.ConvertAll(values.Split(';'), v => v.Trim()), v => v.Length > 0);

        public static bool Contains(this List<WebAnnotationModel.ObjAttribute> listAttributes, string tag) =>
            //We cannot use the built-in contains function because ObjAttribute equality comparer also checks the value of the attribute
            listAttributes.Exists(a => a.Name == tag);

        public static int RemoveAll(this List<WebAnnotationModel.ObjAttribute> listAttributes, string tag) =>
            //We cannot use the built-in contains function because ObjAttribute equality comparer also checks the value of the attribute
            listAttributes.RemoveAll(a => a.Name == tag);
    }

}
