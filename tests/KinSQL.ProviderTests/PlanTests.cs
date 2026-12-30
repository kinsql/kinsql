using KinSQL.Core.Admin;
using KinSQL.Provider.MySql;
using Xunit;

namespace KinSQL.ProviderTests;

/// <summary>Plans of versions that are not always there to ask them.</summary>
public class PlanTests
{
    [Fact]
    public void ReadsTheTreeOfMySql()
    {
        var plan = MySqlSession.ReadTree("""
            -> Sort: c.name  (actual time=0.112..0.113 rows=3 loops=1)
                -> Table scan on <temporary>  (actual time=0.1..0.101 rows=3 loops=1)
                    -> Aggregate using temporary table  (actual time=0.0987..0.0987 rows=3 loops=1)
                        -> Nested loop inner join  (cost=1.33 rows=1.67) (actual time=0.0512..0.0689 rows=4 loops=1)
                            -> Filter: (s.total > 5)  (cost=0.75 rows=1.67) (actual time=0.0291..0.0351 rows=4 loops=1)
                                -> Table scan on s  (cost=0.75 rows=5) (actual time=0.0274..0.0322 rows=5 loops=1)
                            -> Single-row index lookup on c using PRIMARY (id=s.client_id)  (cost=0.31 rows=1) (actual time=0.00706..0.00711 rows=1 loops=4)
                            -> Index lookup on d using d_id (id=c.id)  (cost=1e+6 rows=1.5e+6) (never executed)
            """, true);
        var sort = Assert.Single(plan.Roots);
        Assert.Equal((PlanKind.Sort, "Sort", "c.name", 0.113, 3d), (sort.Kind, sort.Operation, sort.Detail, sort.Time, sort.Rows));
        Assert.Equal(0.113, plan.Execution);
        var join = sort.All().Single(node => node.Kind == PlanKind.Join);
        Assert.Equal(3, join.Children.Count);
        Assert.Equal((PlanKind.Filter, "(s.total > 5)", 1.67), (join.Children[0].Kind, join.Children[0].Filter, join.Children[0].EstimatedRows));
        Assert.Equal(("s", 5d, 5d), (join.Children[0].Children[0].Table, join.Children[0].Children[0].Rows, join.Children[0].Children[0].EstimatedRows));
        var lookup = join.Children[1];
        Assert.Equal((PlanKind.IndexScan, "c", "PRIMARY", "id=s.client_id", 4d), (lookup.Kind, lookup.Table, lookup.Index, lookup.Match, lookup.Loops));
        Assert.Equal((0d, 1500000d), (join.Children[2].Loops, join.Children[2].EstimatedRows));
    }

    [Fact]
    public void ReadsTheJsonOfMySql5()
    {
        var plan = MySqlSession.ReadJson("""
            {"query_block": {"select_id": 1, "cost_info": {"query_cost": "9.00"}, "ordering_operation": {"using_filesort": true, "grouping_operation": {"using_temporary_table": true, "nested_loop": [
              {"table": {"table_name": "s", "access_type": "ALL", "rows_examined_per_scan": 5, "rows_produced_per_join": 1, "filtered": "33.33", "attached_condition": "(`s`.`total` > 5)"}},
              {"table": {"table_name": "c", "access_type": "eq_ref", "key": "PRIMARY", "ref": ["shop.s.client_id"], "rows_examined_per_scan": 1, "rows_produced_per_join": 1}}]}}}}
            """, false);
        var nodes = Assert.Single(plan.Roots).All().ToList();
        Assert.Equal(["Sort", "Group", "Nested loop", "Table scan", "Single-row index lookup"], nodes.Select(node => node.Operation));
        Assert.Equal(("s", "(`s`.`total` > 5)"), (nodes[3].Table, nodes[3].Filter));
        Assert.Equal(("PRIMARY", "shop.s.client_id"), (nodes[4].Index, nodes[4].Match));
    }
}
