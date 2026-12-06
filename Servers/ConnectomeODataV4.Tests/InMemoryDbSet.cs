using System;
using System.Collections;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Linq.Expressions;

namespace ConnectomeODataV4.Tests
{
    /// <summary>EF6 test double: a <see cref="DbSet{T}"/> that queries a list with LINQ to Objects.</summary>
    internal sealed class InMemoryDbSet<T>(IEnumerable<T> rows) : DbSet<T>, IQueryable<T> where T : class
    {
        private readonly IQueryable<T> _rows = rows.ToList().AsQueryable();

        Type IQueryable.ElementType => _rows.ElementType;
        Expression IQueryable.Expression => _rows.Expression;
        IQueryProvider IQueryable.Provider => _rows.Provider;
        IEnumerator<T> IEnumerable<T>.GetEnumerator() => _rows.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => _rows.GetEnumerator();
    }
}
