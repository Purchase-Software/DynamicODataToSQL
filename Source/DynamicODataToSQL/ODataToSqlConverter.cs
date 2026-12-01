namespace DynamicODataToSQL;

using System;
using System.Collections.Generic;

using DynamicODataToSQL.Interfaces;

using Microsoft.OData.UriParser;

using SqlKata;
using SqlKata.Compilers;

/// <inheritdoc/>
/// <summary>
/// Initializes a new instance of the <see cref="ODataToSqlConverter"/> class.
/// </summary>
/// <param name="edmModelBuilder">edmModelBuilder.</param>
/// <param name="sqlCompiler">sqlCompiler.</param>
public class ODataToSqlConverter(IEdmModelBuilder edmModelBuilder, Compiler sqlCompiler) : IODataToSqlConverter
{
    public const string SPACESIGNREPLACEMENT = "_x0020_";

    private readonly IEdmModelBuilder _edmModelBuilder = edmModelBuilder ?? throw new ArgumentNullException(nameof(edmModelBuilder));
    private readonly Compiler _sqlCompiler = sqlCompiler ?? throw new ArgumentNullException(nameof(sqlCompiler));

    /// <inheritdoc/>
    public (string, IDictionary<string, object>) ConvertToSQL(
        string tableName,
        IDictionary<string, string> odataQuery,
        bool count = false,
        bool tryToParseDates = false)
    {
        var query = BuildSqlKataQuery(tableName, odataQuery, count, tryToParseDates);
        return CompileSqlKataQuery(query);
    }

    public (string, IDictionary<string, object>) ConvertToSQLFilterOnly(
        string tableName,
        IDictionary<string, string> odataQuery,
        bool count = false,
        bool tryToParseDates = false)
    {
        var query = BuildSqlKataQueryFilterOnly(tableName, odataQuery, count, tryToParseDates);
        var ConvertedQuery = CompileSqlKataQuery(query);

        var queryString = ConvertedQuery.Item1;

        queryString = queryString.Contains("WHERE", StringComparison.OrdinalIgnoreCase)
            ? queryString.Substring(queryString.IndexOf("WHERE", StringComparison.OrdinalIgnoreCase) + 5).TrimStart()
            : "";

        ConvertedQuery.Item1 = queryString;

        return ConvertedQuery;
    }

    public Query ConvertToSQLKataQuery(
        string tableName,
        IDictionary<string, string> odataQuery,
        bool count = false,
        bool tryToParseDates = false) => BuildSqlKataQuery(tableName, odataQuery, count, tryToParseDates);



    public (string, IDictionary<string, object>) ConvertToSqlFromRawSql(
        string rawSql,
        IDictionary<string, string> odataQuery,
        bool count = false,
        bool tryToParseDates = false)
    {
        var query = BuildSqlKataQueryFromRawSql(rawSql, odataQuery, count, tryToParseDates);
        return CompileSqlKataQuery(query);
    }

    public (string, IDictionary<string, object>) AddParametersToExistingSql(
        string rawSql,
        IDictionary<string, string> odataQuery,
        bool count = false,
        bool tryToParseDates = false)
    {
        var query = BuildSqlKataQuery("placeholder", odataQuery, count, tryToParseDates);

        var temp = new Query("DummyTable");

        foreach (var clause in query.Clauses)
        {
            if (clause is AbstractCondition || clause is OrderByClause)
            {
                temp.Clauses.Add(clause);
            }
        }


        var ConvertedQuery = CompileSqlKataQuery(query);

        string queryString = ConvertedQuery.Item1;

        var whereIndex = queryString.IndexOf("WHERE", StringComparison.OrdinalIgnoreCase);
        var orderIndex = queryString.IndexOf("ORDER BY", StringComparison.OrdinalIgnoreCase);

        string where = null;
        string order = null;

        if (whereIndex >= 0)
        {
            where = orderIndex >= 0
                ? queryString.Substring(whereIndex, orderIndex - whereIndex)
                : queryString.Substring(whereIndex);
        }

        if (orderIndex >= 0)
        {
            order = queryString.Substring(orderIndex);
        }

        string newQuery = rawSql;


        var oldWhereIndex = rawSql.IndexOf("WHERE", StringComparison.OrdinalIgnoreCase);
        var oldOrderIndex = rawSql.IndexOf("ORDER BY", StringComparison.OrdinalIgnoreCase);

        if (whereIndex >= 0)
        {

            if (oldWhereIndex > 0)
            {
                where = where.Replace("WHERE", "AND");
            }

            if (oldOrderIndex > 0)
            {
                newQuery = newQuery.Insert(oldOrderIndex, where);
            }
            else
            {
                newQuery = newQuery + " " + where;
            }


        }

        if (orderIndex >= 0)
        {
            if (oldOrderIndex > 0)
            {
                newQuery = newQuery.Replace("ORDER BY", order+",");
            }
            else
            {
                newQuery = newQuery + " " + order;
            }
        }



        ConvertedQuery.Item1 = newQuery;

        return ConvertedQuery;
    }

    public Query ConvertToSQLKataQueryFromRawSql(
        string rawSql,
        IDictionary<string, string> odataQuery,
        bool count = false,
        bool tryToParseDates = false) => BuildSqlKataQueryFromRawSql(rawSql, odataQuery, count, tryToParseDates);


    private Query BuildSqlKataQueryFromRawSql(
        string rawSql,
        IDictionary<string, string> odataQuery,
        bool count,
        bool tryToParseDates)
    {
        if (string.IsNullOrWhiteSpace(rawSql))
        {
            throw new ArgumentNullException(nameof(rawSql));
        }

        var tableName = "RawSql";
        var query = new Query(tableName);
        query = BuildSqlKataQueryFromOdataParameters(query, tableName, odataQuery, count, tryToParseDates);

        query.WithRaw(tableName, rawSql);

        return query;
    }

    private Query BuildSqlKataQuery(
        string tableName,
        IDictionary<string, string> odataQuery,
        bool count,
        bool tryToParseDates)
    {
        if (string.IsNullOrWhiteSpace(tableName))
        {
            throw new ArgumentNullException(nameof(tableName));
        }

        var query = new Query(tableName);

        return BuildSqlKataQueryFromOdataParameters(query, tableName, odataQuery, count, tryToParseDates);
    }

    private Query BuildSqlKataQueryFilterOnly(
        string tableName,
        IDictionary<string, string> odataQuery,
        bool count,
        bool tryToParseDates)
    {
        if (string.IsNullOrWhiteSpace(tableName))
        {
            throw new ArgumentNullException(nameof(tableName));
        }

        var query = new Query();

        return BuildSqlKataQueryFromOdataParametersFilterOnly(query, tableName, odataQuery, count, tryToParseDates);
    }

    private Query BuildSqlKataQueryFromOdataParameters(Query query, string modelName, IDictionary<string, string> odataQuery, bool count, bool tryToParseDates)
    {
        var parser = GetParser(modelName, odataQuery);

        var applyClause = parser.ParseApply();
        var filterClause = parser.ParseFilter();
        var top = parser.ParseTop();
        var skip = parser.ParseSkip();
        var orderbyClause = parser.ParseOrderBy();
        var selectClause = parser.ParseSelectAndExpand();

        if (applyClause != null)
        {
            query = new ApplyClauseBuilder(_sqlCompiler).BuildApplyClause(query, applyClause, tryToParseDates);
            if (filterClause != null || selectClause != null)
            {
                query = new Query().From(query, "apply");
            }
        }

        if (filterClause != null)
        {
            query = filterClause.Expression.Accept(new FilterClauseBuilder(query, tryToParseDates));
        }

        if (count)
        {
            query = query.AsCount();
        }
        else
        {
            if (top.HasValue)
            {
                query = query.Take(Convert.ToInt32(top.Value));
            }

            if (skip.HasValue)
            {
                query = query.Skip(Convert.ToInt32(skip.Value));
            }

            if (orderbyClause != null)
            {
                query = BuildOrderByClause(query, orderbyClause);
            }

            if (selectClause != null)
            {
                query = BuildSelectClause(query, selectClause);
            }
        }

        return query;
    }
    private Query BuildSqlKataQueryFromOdataParametersFilterOnly(Query query, string modelName, IDictionary<string, string> odataQuery, bool count, bool tryToParseDates)
    {
        var parser = GetParser(modelName, odataQuery);

        var filterClause = parser.ParseFilter();

        if (filterClause != null)
        {
            query = filterClause.Expression.Accept(new FilterClauseBuilder(query, tryToParseDates));
        }

        return query;
    }
    private ODataQueryOptionParser GetParser(string name, IDictionary<string, string> odataQuery)
    {
        var result = _edmModelBuilder.BuildTableModel(name);
        var model = result.Item1;
        var entityType = result.Item2;
        var entitySet = result.Item3;
        var parser = new ODataQueryOptionParser(model, entityType, entitySet, odataQuery);
        parser.Resolver.EnableCaseInsensitive = true;
        parser.Resolver.EnableNoDollarQueryOptions = true;
        return parser;
    }

    private (string, IDictionary<string, object>) CompileSqlKataQuery(Query query)
    {
        var sqlResult = _sqlCompiler.Compile(query);
        return (sqlResult.Sql, sqlResult.NamedBindings);
    }

    private static Query BuildOrderByClause(Query query, OrderByClause orderbyClause)
    {
        while (orderbyClause != null)
        {
            var direction = orderbyClause.Direction;
            var expressionName = GetSingleValuePropertyAccessNodeName(orderbyClause.Expression);
            if (expressionName is not null)
            {
                if (direction == OrderByDirection.Ascending)
                {
                    query = query.OrderBy(expressionName.Trim().Replace(SPACESIGNREPLACEMENT, " "));
                }
                else
                {
                    query = query.OrderByDesc(expressionName.Trim().Replace(SPACESIGNREPLACEMENT, " "));
                }
            }

            orderbyClause = orderbyClause.ThenBy;
        }

        return query;
    }

    private static string GetSingleValuePropertyAccessNodeName(SingleValueNode expression)
    {
        if (expression is SingleValueOpenPropertyAccessNode openProperty)
        {
            return openProperty.Name;
        }

        if (expression is SingleValuePropertyAccessNode property)
        {
            return property.Property.Name;
        }

        return null;
    }

    private static Query BuildSelectClause(Query query, SelectExpandClause selectClause)
    {
        if (!selectClause.AllSelected)
        {
            foreach (var selectItem in selectClause.SelectedItems)
            {
                if (selectItem is PathSelectItem path)
                {
                    query = query.Select(path.SelectedPath.FirstSegment.Identifier.Trim().Replace(SPACESIGNREPLACEMENT, " "));
                }
            }
        }

        return query;
    }
}
