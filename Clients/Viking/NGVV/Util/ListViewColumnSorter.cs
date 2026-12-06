using System;
using System.Collections;
using System.Collections.Generic;
using System.Windows.Forms;

namespace Viking.Common
{
    public static class GetTypeExtensions
    {
        public static HashSet<Type> NumericTypes =
        [
            typeof(Byte),
            typeof(SByte),
            typeof(UInt16),
            typeof(UInt32),
            typeof(UInt64),
            typeof(Int16),
            typeof(Int32),
            typeof(Int64),
            typeof(Double),
            typeof(Single),
            typeof(Decimal)
        ];

        public static bool IsNumericType(this Type t)
        {
            if (t is null)
                return false;

            if (GetTypeExtensions.NumericTypes.Contains(t))
                return true;

            if (Nullable.GetUnderlyingType(t) != null)
                return GetTypeExtensions.NumericTypes.Contains(Nullable.GetUnderlyingType(t));

            return false;
        }
    }

    /// <summary>
    /// Summary description for ListViewColumnSorter.
    /// </summary>
    public class ListViewColumnSorter(int SortOnIndex, Type ColumnType) : IComparer
    {
        public int SortIndex = SortOnIndex;
        public bool AscendingSort = true;
        public Type? ColumnType = ColumnType;

        int IComparer.Compare(object A, object B)
        {
            ListViewItem ItemA;
            ListViewItem ItemB;

            ItemA = A as ListViewItem;
            ItemB = B as ListViewItem;

            if (ItemA is null && ItemB is null)
                return 0;
            if (ItemA is null)
                return 1;
            if (ItemB is null)
                return -1;

            ListViewItem.ListViewSubItem SubA = ItemA.SubItems[SortIndex];
            ListViewItem.ListViewSubItem SubB = ItemB.SubItems[SortIndex];

            if (SubA is null && SubB is null)
                return 0;
            if (SubA is null)
                return 1;
            if (SubB is null)
                return -1;

            if (ColumnType != null && ColumnType.IsNumericType())
            {
                if (SubA.Tag is IConvertible convA && SubB.Tag is IConvertible convB)
                {
                    Decimal ValA = convA.ToDecimal(null);
                    Decimal ValB = convB.ToDecimal(null);

                    return AscendingSort ? ValA.CompareTo(ValB) : ValB.CompareTo(ValA);
                }
            }

            // Dates and other comparable values sort by value: a DateTime's text sorts by month first (Docs RC, 2026-12-06).
            if (SubA.Tag is IComparable comparableA && SubB.Tag is not null && SubA.Tag.GetType() == SubB.Tag.GetType())
            {
                int byValue = comparableA.CompareTo(SubB.Tag);
                return AscendingSort ? byValue : -byValue;
            }

            string TextA;
            string TextB;

            if (SubA.Tag != null && SubB.Tag != null)
            {
                TextA = SubA.Tag.ToString();
                TextB = SubB.Tag.ToString();
            }
            else
            {
                TextA = SubA.Text;
                TextB = SubB.Text;
            }

            int byText = NaturalCompare(TextA, TextB);
            return AscendingSort ? byText : -byText;
        }

        /// <summary>
        /// Compares text with runs of digits compared as numbers, so "Cell 9" sorts before "Cell 10" and IDs in names sort
        /// numerically; other characters compare as <see cref="string.CompareTo(string)"/> does.
        /// </summary>
        public static int NaturalCompare(string? a, string? b)
        {
            if (ReferenceEquals(a, b))
                return 0;
            if (a is null)
                return -1;
            if (b is null)
                return 1;

            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    int startA = i, startB = j;
                    while (i < a.Length && char.IsDigit(a[i])) i++;
                    while (j < b.Length && char.IsDigit(b[j])) j++;
                    string runA = a.Substring(startA, i - startA).TrimStart('0');
                    string runB = b.Substring(startB, j - startB).TrimStart('0');
                    if (runA.Length != runB.Length)
                        return runA.Length.CompareTo(runB.Length);
                    int digits = string.CompareOrdinal(runA, runB);
                    if (digits != 0)
                        return digits;
                    continue;
                }

                int c = string.Compare(a, i, b, j, 1, StringComparison.CurrentCulture);
                if (c != 0)
                    return c;
                i++;
                j++;
            }

            return (a.Length - i).CompareTo(b.Length - j);
        }
    }
}
