// =============================================================================
// FILE: TableGateway.Sql.cs
// PURPOSE: SQL template generation and caching infrastructure.
//
// AI SUMMARY:
// - Contains cached SQL template classes:
//   * CachedSqlTemplates - Pre-built INSERT, UPDATE, DELETE SQL strings + upsert fragments
//     Fields include: InsertSql, UpsertColumns, UpsertParameterNames, UpsertUpdateFragment,
//     UpsertOnConflictVersionWhere (ON CONFLICT WHERE version predicate), VersionIncrementClause,
//     UpdateSqlPrefix/Suffix, IdEqualityWhereBody/Nullable, UpdateColumns/WrappedNames.
//   * CachedContainerTemplates - Pre-configured SqlContainer instances
// - SQL templates are cached per dialect instance.
// - Template building methods:
//   * GetTemplatesForDialect() / GetContainerTemplatesForDialect() - Lazy template initialization
// - Helper methods for column lists and parameter naming.
// - CreateTemplateRowId() - Creates placeholder ID for template building.
// - Performance: Templates built once per dialect, then cloned for use.
// =============================================================================

using pengdows.crud.dialects;
using pengdows.crud.@internal;

namespace pengdows.crud;

/// <summary>
/// TableGateway partial: SQL template generation and caching.
/// </summary>
public partial class TableGateway<TEntity, TRowID>
{
    private class CachedSqlTemplates
    {
        public string InsertSql = null!;
        public List<IColumnInfo> InsertColumns = null!;
        public List<string> InsertParameterNames = null!;

        public List<IColumnInfo> UpsertColumns = null!;
        public List<string> UpsertParameterNames = null!;

        public string DeleteSql = null!;

        // UpdateSql split into prefix/suffix to allow direct StringBuilder appends,
        // eliminating the string.Format call and intermediate string allocation per UPDATE.
        public string UpdateSqlPrefix = null!; // "UPDATE tbl SET "
        public string UpdateSqlSuffix = null!; // " WHERE idcol = "

        // Pre-built version increment fragment (", vercol = vercol + 1") or null when not applicable.
        public string? VersionIncrementClause;

        // Pre-built upsert UPDATE SET fragment: the MERGE form ("col = s.col") when the dialect
        // supports MERGE, otherwise the same text as UpsertUpdateFragmentOnConflict.
        // Null for dialects that don't support upsert or where it could not be pre-built.
        public string? UpsertUpdateFragment;

        // The columns UpsertUpdateFragment's MERGE form sets, for MergeBindsValuesDirectly (WRT-004).
        public List<IColumnInfo>? UpsertMergeUpdateColumns;

        // Pre-built SET fragment for ON CONFLICT / ON DUPLICATE KEY statements (single-row and
        // batch), e.g. "col = EXCLUDED.col". Null when the dialect supports neither.
        public string? UpsertUpdateFragmentOnConflict;

        public List<IColumnInfo> UpdateColumns = null!;

        // Pre-wrapped column names for UpdateColumns — eliminates per-call ConcurrentDictionary lookups
        // in BuildSetClause. Indexed in parallel with UpdateColumns.
        public string[] UpdateColumnWrappedNames = null!;

        // Pre-built single-ID WHERE body for equality retrieval: e.g., "\"Id\" = @p0"
        // Dialect-specific — eliminates a per-call _queryCache lookup.
        // Null when entity has no [Id] column.
        public string? IdEqualityWhereBody;

        // Pre-built single-ID WHERE body when a NULL may also match:
        // e.g., "(\"Id\" = @p0 OR \"Id\" IS NULL)"
        // Null when entity has no [Id] column.
        public string? IdEqualityNullableWhereBody;

        // "WHERE \"table\".\"Version\" = EXCLUDED.\"Version\"" for ON CONFLICT WHERE dialects.
        // Null when entity has no [Version] column or dialect does not support SupportsOnConflictWhere.
        public string? UpsertOnConflictVersionWhere;
    }

    private class CachedContainerTemplates
    {
        public ISqlContainer? GetByIdTemplate;
        public ISqlContainer? GetByIdsTemplate;
        public ISqlContainer InsertTemplate = null!;
        // The INSERT ... RETURNING (or dialect equivalent) for a database-generated [Id] (PERF-016).
        public ISqlContainer? InsertReturningTemplate;
        public ISqlContainer? DeleteByIdTemplate;

        public ISqlContainer BaseRetrieveTemplate = null!;
        // Update and Upsert cannot be cached as templates because NULL inlining
        // in BuildSetClause makes the parameter structure vary per entity instance.
    }

    private static TRowID CreateTemplateRowId()
    {
        if (typeof(TRowID).IsValueType)
        {
            return default!;
        }

        if (typeof(TRowID) == typeof(string))
        {
            return (TRowID)(object)string.Empty;
        }

        throw new InvalidOperationException(
            $"Unsupported row-id type for template generation: {typeof(TRowID)}.");
    }

    private static IReadOnlyCollection<TRowID> CreateTemplateRowIds(int count)
    {
        if (count <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        var values = new TRowID[count];
        for (var i = 0; i < count; i++)
        {
            values[i] = CreateTemplateRowId();
        }

        return values;
    }

    /// <summary>
    /// Dialect-Specific SQL Template Caching
    /// 
    /// This optimization caches SQL templates directly for each database dialect,
    /// eliminating runtime token replacement and string transformation overhead.
    /// Templates are built once per dialect and reused for all subsequent operations.
    /// 
    /// Benefits:
    /// 1. Zero transformation cost - templates are ready to use
    /// 2. Reduced memory allocations from string operations
    /// 3. Better cache locality per database type
    /// 4. Simpler code path without regex and string replacements
    /// </summary>
    private CachedSqlTemplates BuildCachedSqlTemplatesForDialect(ISqlDialect dialect)
    {
        var idCol = _tableInfo.Columns.Values.FirstOrDefault(c => c.IsId);

        var insertColumns = _tableInfo.Columns.Values
            .Where(c => !c.IsNonInsertable && (!c.IsId || c.IsIdWritable))
            .Where(c => _auditValueResolver != null || (!c.IsCreatedBy && !c.IsLastUpdatedBy))
            .OrderBy(c => c.Ordinal)
            .ToList();

        var wrappedCols = new List<string>(insertColumns.Count);
        for (var i = 0; i < insertColumns.Count; i++)
        {
            wrappedCols.Add(dialect.WrapSimpleName(insertColumns[i].Name));
        }

        var paramNames = new List<string>(insertColumns.Count);
        var valuePlaceholders = new List<string>(insertColumns.Count);
        for (var i = 0; i < insertColumns.Count; i++)
        {
            var name = $"i{i}";
            paramNames.Add(name);
            var placeholder = dialect.MakeParameterName(name);
            if (dialect.RendersColumnArgument(insertColumns[i]))
            {
                placeholder = dialect.RenderColumnArgument(placeholder, insertColumns[i]);
            }

            valuePlaceholders.Add(placeholder);
        }

        var insertSql = dialect.InsertsFromSelect(insertColumns)
            ? $"INSERT INTO {BuildWrappedTableName(dialect)} ({string.Join(", ", wrappedCols)}) SELECT {string.Join(", ", valuePlaceholders)}"
            : $"INSERT INTO {BuildWrappedTableName(dialect)} ({string.Join(", ", wrappedCols)}) VALUES ({string.Join(", ", valuePlaceholders)})";

        // Upsert columns: align with insertable columns (exclude non-insertable, non-writable Id, audit rules)
        var upsertColumns = insertColumns;
        var upsertParamNames = new List<string>(upsertColumns.Count);
        for (var i = 0; i < upsertColumns.Count; i++)
        {
            upsertParamNames.Add($"i{i}");
        }

        // Delete and Update SQL require an ID column; null when entity has no [Id]
        string? deleteSql = null;
        string? updateSqlPrefix = null;
        string? updateSqlSuffix = null;
        List<IColumnInfo>? updateColumns = null;

        if (idCol != null)
        {
            deleteSql =
                $"DELETE FROM {BuildWrappedTableName(dialect)} WHERE {WrapColumnReference(dialect, idCol.Name)} = {{0}}";

            updateColumns = _tableInfo.Columns.Values
                .Where(c => !c.IsId && !c.IsVersion && !c.IsNonUpdateable && !c.IsCreatedBy && !c.IsCreatedOn)
                .OrderBy(c => c.Ordinal)
                .ToList();

            // Split into prefix/suffix for direct StringBuilder appends — eliminates string.Format per call
            updateSqlPrefix = $"UPDATE {BuildWrappedTableName(dialect)} SET ";
            updateSqlSuffix = $" WHERE {WrapColumnReference(dialect, idCol.Name)} = ";
        }

        // Pre-build single-ID equality WHERE body — dialect-specific, stored in CachedSqlTemplates.
        string? idEqualityWhereBody = null;
        string? idEqualityNullableWhereBody = null;
        if (idCol != null)
        {
            var wrappedIdName = dialect.WrapSimpleName(idCol.Name);
            var pName = dialect.MakeParameterName("p0");
            idEqualityWhereBody = string.Concat(wrappedIdName, " = ", pName);
            idEqualityNullableWhereBody =
                $"({wrappedIdName} = {pName}{SqlFragments.Or}{wrappedIdName} IS NULL)";
        }

        // Pre-build ON CONFLICT WHERE version predicate for PostgreSQL/CockroachDB batch upsert.
        string? upsertOnConflictVersionWhere = null;
        if (_versionColumn != null && !_versionColumn.IsOpaqueVersionColumn()
            && dialect.SupportsOnConflictWhere)
        {
            var wrappedVer = dialect.WrapSimpleName(_versionColumn.Name);
            var wrappedTable = BuildWrappedTableName(dialect);
            upsertOnConflictVersionWhere = $"WHERE {wrappedTable}.{wrappedVer} = EXCLUDED.{wrappedVer}";
        }

        // Cache version increment clause; null for byte[] (rowversion/timestamp — DB handles increment)
        string? versionIncrementClause = null;
        if (_versionColumn != null && !_versionColumn.IsOpaqueVersionColumn())
        {
            versionIncrementClause =
                $", {dialect.WrapSimpleName(_versionColumn.Name)} = {WrapColumnReference(dialect, _versionColumn.Name)} + 1";
        }

        // Upsert should never update conflict key columns (e.g., Oracle MERGE forbids it).
        var upsertKeyColumns = _tableInfo.PrimaryKeys.Count > 0
            ? _tableInfo.PrimaryKeys
            : _idColumn != null
                ? new[] { _idColumn }
                : Array.Empty<IColumnInfo>();
        HashSet<IColumnInfo>? upsertKeySet = upsertKeyColumns.Count > 0
            ? new HashSet<IColumnInfo>(upsertKeyColumns)
            : null;

        // Pre-build the upsert UPDATE SET fragment (deterministic per dialect+entity+auditResolver config).
        // Eliminates the per-call SbLite loop in BuildUpsertOnConflict/OnDuplicate/Merge.
        // Two fragments, because one dialect can need both: PostgreSQL 15+ uses MERGE for a single
        // row (source alias "s", target alias "t") and ON CONFLICT for batches (EXCLUDED, no alias).
        string? upsertUpdateFragment = null;
        string? upsertUpdateFragmentOnConflict = null;
        List<IColumnInfo>? upsertMergeUpdateColumns = null;
        if (updateColumns != null)
        {
            if (dialect.SupportsMerge)
            {
                var frag = SbLite.Create(stackalloc char[SbLite.DefaultStack]);
                try
                {
                    var tp = dialect.MergeUpdateRequiresTargetAlias ? "t." : "";
                    foreach (var col in updateColumns)
                    {
                        if (upsertKeySet?.Contains(col) == true)
                        {
                            continue;
                        }
                        if (_auditValueResolver == null && col.IsLastUpdatedBy)
                        {
                            continue;
                        }
                        if (frag.Length > 0)
                        {
                            frag.Append(", ");
                        }
                        frag.Append(tp);
                        frag.Append(dialect.WrapSimpleName(col.Name));
                        frag.Append(" = s.");
                        frag.Append(dialect.WrapSimpleName(col.Name));
                        (upsertMergeUpdateColumns ??= new List<IColumnInfo>()).Add(col);
                    }

                    if (_versionColumn != null && !_versionColumn.IsOpaqueVersionColumn())
                    {
                        var wrappedVersion = dialect.WrapSimpleName(_versionColumn.Name);
                        frag.Append(", ");
                        frag.Append(tp);
                        frag.Append(wrappedVersion);
                        // The right-hand side always reads the target row: unqualified, it is
                        // ambiguous on engines that expose the source's column too (PostgreSQL).
                        frag.Append(" = t.");
                        frag.Append(wrappedVersion);
                        frag.Append(" + 1");
                    }

                    if (frag.Length > 0)
                    {
                        upsertUpdateFragment = frag.ToString();
                    }
                }
                finally
                {
                    frag.Dispose();
                }
            }

            if (dialect.SupportsInsertOnConflict || dialect.SupportsOnDuplicateKey)
            {
                // ON CONFLICT (e.g. PostgreSQL/CockroachDB/SQLite) or ON DUPLICATE KEY UPDATE (MySQL/MariaDB)
                var frag = SbLite.Create(stackalloc char[SbLite.DefaultStack]);
                try
                {
                    try
                    {
                        foreach (var col in updateColumns)
                        {
                            if (upsertKeySet?.Contains(col) == true)
                            {
                                continue;
                            }
                            if (_auditValueResolver == null && col.IsLastUpdatedBy)
                            {
                                continue;
                            }
                            if (frag.Length > 0)
                            {
                                frag.Append(", ");
                            }
                            frag.Append(dialect.WrapSimpleName(col.Name));
                            frag.Append(" = ");
                            frag.Append(dialect.UpsertIncomingColumn(col.Name));
                        }

                        if (_versionColumn != null && !_versionColumn.IsOpaqueVersionColumn())
                        {
                            var wrappedVersion = dialect.WrapSimpleName(_versionColumn.Name);
                            frag.Append(", ");
                            frag.Append(wrappedVersion);
                            frag.Append(" = ");
                            if (dialect.SupportsInsertOnConflict ||
                                !string.IsNullOrEmpty(dialect.UpsertIncomingAlias))
                            {
                                // EXCLUDED (ON CONFLICT) and MySQL 8.0.19+'s "AS incoming" row alias
                                // both carry the same column, so an unqualified reference is
                                // rejected as ambiguous.
                                frag.Append(BuildWrappedTableName(dialect));
                                frag.Append(".");
                            }
                            frag.Append(wrappedVersion);
                            frag.Append(" + 1");
                        }
                    }
                    catch (NotSupportedException)
                    {
                        // Dialect doesn't support upsert (e.g., FakeDb default dialect)
                        frag.Clear();
                    }

                    if (frag.Length > 0)
                    {
                        upsertUpdateFragmentOnConflict = frag.ToString();
                    }
                }
                finally
                {
                    frag.Dispose();
                }
            }

            upsertUpdateFragment ??= upsertUpdateFragmentOnConflict;
        }

        // Pre-wrap UpdateColumn names to eliminate per-call ConcurrentDictionary lookups in BuildSetClause.
        string[] updateColumnWrappedNames;
        if (updateColumns != null)
        {
            updateColumnWrappedNames = new string[updateColumns.Count];
            for (var i = 0; i < updateColumns.Count; i++)
            {
                updateColumnWrappedNames[i] = dialect.WrapSimpleName(updateColumns[i].Name);
            }
        }
        else
        {
            updateColumnWrappedNames = Array.Empty<string>();
        }

        return new CachedSqlTemplates
        {
            InsertSql = insertSql,
            InsertColumns = insertColumns,
            InsertParameterNames = paramNames,
            UpsertColumns = upsertColumns,
            UpsertParameterNames = upsertParamNames,
            DeleteSql = deleteSql!,
            UpdateSqlPrefix = updateSqlPrefix!,
            UpdateSqlSuffix = updateSqlSuffix!,
            VersionIncrementClause = versionIncrementClause,
            UpsertUpdateFragment = upsertUpdateFragment,
            UpsertMergeUpdateColumns = upsertMergeUpdateColumns,
            UpsertUpdateFragmentOnConflict = upsertUpdateFragmentOnConflict,
            UpdateColumns = updateColumns!,
            UpdateColumnWrappedNames = updateColumnWrappedNames,
            IdEqualityWhereBody = idEqualityWhereBody,
            IdEqualityNullableWhereBody = idEqualityNullableWhereBody,
            UpsertOnConflictVersionWhere = upsertOnConflictVersionWhere
        };
    }

    private CachedSqlTemplates GetTemplatesForDialect(ISqlDialect dialect)
    {
        // Fast path first: GetValue allocates its factory delegate (and closure) even on a hit.
        if (_templatesByDialect.TryGetValue(dialect, out var cached))
        {
            return cached.Value;
        }

        return AddTemplatesForDialect(dialect);
    }

    // Separate from GetTemplatesForDialect so its closure isn't allocated on a cache hit.
    private CachedSqlTemplates AddTemplatesForDialect(ISqlDialect dialect)
    {
        return _templatesByDialect
            .GetValue(dialect, _ => new Lazy<CachedSqlTemplates>(() =>
                BuildCachedSqlTemplatesForDialect(dialect)))
            .Value;
    }

    private CachedContainerTemplates BuildCachedContainerTemplatesForDialect(ISqlDialect dialect,
        IExecutionContext context)
    {
        // These templates are pure dialect-scoped SQL/parameter-shape artifacts, cached once per dialect for
        // this TableGateway instance's lifetime and never executed themselves: every real per-call use clones
        // from them. If the context that triggers this one-time build is a RetryContext, priming against it
        // directly would queue these throwaway samples into its retry queue as if they were real commands.
        // Unwrap to the RetryContext's plain wrapped context, which has no such side effect.
        if (context is RetryContext retryContext)
        {
            context = retryContext.WrappedContext;
        }

        // Build pre-configured containers with parameters for common operations
        var templates = new CachedContainerTemplates();

        // ID-dependent templates are only built when the entity has an [Id] column
        if (_idColumn != null)
        {
            // GetById - always use single-parameter equality for minimal per-call overhead
            templates.GetByIdTemplate = BuildRetrieveInternal(CreateTemplateRowIds(1), "", context, false);

            // GetByIds - two-ID template (reused for exactly two IDs on non-set-valued dialects)
            templates.GetByIdsTemplate = BuildRetrieveInternal(CreateTemplateRowIds(2), "", context, false);

            // Delete by ID - build directly to avoid circular dependency with BuildDelete fast path
            templates.DeleteByIdTemplate = BuildDeleteDirect(CreateTemplateRowId(), context);

            // Rendered once here, so every clone shares the text (PERF-019, PERF-031).
            ((SqlContainer)templates.GetByIdTemplate).RenderTemplateText();
            ((SqlContainer)templates.GetByIdsTemplate).RenderTemplateText();
            ((SqlContainer)templates.DeleteByIdTemplate).RenderTemplateText();
        }

        // BaseRetrieve - build directly to avoid circular dependency with BuildBaseRetrieve fast path
        templates.BaseRetrieveTemplate = BuildBaseRetrieveDirect("a", context, dialect);

        // Insert - build directly to avoid circular dependency with PrepareInsertContainer fast path.
        // Skip MutateEntityForInsert since we only need the SQL structure and parameter names,
        // not real entity values (those are set via SetParameterValue on each clone).
        var sampleEntity = new TEntity();
        var sqlTemplate = GetTemplatesForDialect(dialect);
        var (insertContainer, _) = BuildInsertContainerDirect(sampleEntity, context, dialect, sqlTemplate);
        insertContainer.Query.Replace(PrefixClausePlaceholder, string.Empty);
        insertContainer.Query.Replace(OutputClausePlaceholder, string.Empty);
        insertContainer.Query.Replace(ReturningClausePlaceholder, string.Empty);
        ((SqlContainer)insertContainer).RenderTemplateText();
        templates.InsertTemplate = insertContainer;

        if (UsesReturningTemplate(dialect))
        {
            var (returningContainer, _) = BuildInsertContainerDirect(new TEntity(), context, dialect, sqlTemplate);
            ApplyReturningClauses(returningContainer, dialect, withReturning: true);
            ((SqlContainer)returningContainer).RenderTemplateText();
            templates.InsertReturningTemplate = returningContainer;
        }

        return templates;
    }

    private CachedContainerTemplates GetContainerTemplatesForDialect(ISqlDialect dialect, IExecutionContext context)
    {
        // Fast path first: GetValue allocates its factory delegate (and closure) even on a hit.
        if (_containersByDialect.TryGetValue(dialect, out var cached) && cached.IsValueCreated)
        {
            return cached.Value;
        }

        return AddContainerTemplatesForDialect(dialect, context);
    }

    // Separate from GetContainerTemplatesForDialect so its closure isn't allocated on a cache hit.
    private CachedContainerTemplates AddContainerTemplatesForDialect(ISqlDialect dialect, IExecutionContext context)
    {
        try
        {
            return _containersByDialect
                .GetValue(dialect, _ => new Lazy<CachedContainerTemplates>(() =>
                    BuildCachedContainerTemplatesForDialect(dialect, context)))
                .Value;
        }
        catch (Exception ex) when (ex is not ObjectDisposedException)
        {
            // A disposed context is reported as such, not as a template failure.
            throw new exceptions.TemplateInitializationException(
                $"Failed to build SQL container templates for {dialect.DatabaseType}.", ex);
        }
    }
}
