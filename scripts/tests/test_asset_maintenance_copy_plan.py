"""Exercise the production history predicate without connecting to either database."""
import runpy
import sqlite3
import unittest
from pathlib import Path


class AssetMaintenanceCopyPlanTests(unittest.TestCase):
    def test_history_closure_retains_deleted_nodes_and_omits_uncopied_performers(self):
        module = runpy.run_path(str(Path(__file__).resolve().parents[1] / "copy_dev_to_supabase.py"))
        plan = module["PLAN"]
        tables = [table for table, _, _ in plan]
        self.assertGreater(tables.index("asset_maintenance"), tables.index("work_order"))
        self.assertGreater(tables.index("asset_maintenance"), tables.index("iot_node_identity"))
        predicate, order = {table: (predicate, order) for table, predicate, order in plan}["asset_maintenance"]
        self.assertEqual("created_at, length(maintenance_id), maintenance_id", order)
        with sqlite3.connect(":memory:") as db:
            db.execute("ATTACH DATABASE ':memory:' AS public")
            db.executescript("""
                CREATE TABLE public.app_user(user_id TEXT, username TEXT);
                CREATE TABLE public.electrical_cabinet(cabinet_id TEXT, commune_id TEXT);
                CREATE TABLE public.iot_node_identity(node_id TEXT, commune_id TEXT);
                CREATE TABLE public.pole(pole_id TEXT, commune_id TEXT);
                CREATE TABLE public.work_order(work_order_id TEXT, commune_id TEXT);
                CREATE TABLE public.asset_maintenance(maintenance_id TEXT, commune_id TEXT,
                    performed_by TEXT, cabinet_id TEXT, node_id TEXT, work_order_id TEXT, pole_id TEXT);
                INSERT INTO public.app_user VALUES ('worker','crew'),('excluded','not-selected');
                INSERT INTO public.electrical_cabinet VALUES ('cabinet','COM-001'),('foreign','COM-999');
                INSERT INTO public.iot_node_identity VALUES ('deleted-node','COM-001');
                INSERT INTO public.pole VALUES ('pole','COM-001'),('foreign-pole','COM-999');
                INSERT INTO public.work_order VALUES ('order','COM-001');
                INSERT INTO public.asset_maintenance VALUES
                    ('pole-visit','COM-001','worker',NULL,NULL,NULL,'pole'),
                    ('missing-pole','COM-001','worker',NULL,NULL,NULL,'missing'),
                    ('excluded-pole','COM-001','worker',NULL,NULL,NULL,'foreign-pole'),
                    ('cabinet-visit','COM-001','worker','cabinet',NULL,NULL,NULL),
                    ('retained-node-visit','COM-001','worker',NULL,'deleted-node','order',NULL),
                    ('excluded-performer','COM-001','excluded','cabinet',NULL,NULL,NULL),
                    ('excluded-cabinet','COM-001','worker','foreign',NULL,NULL,NULL),
                    ('missing-identity','COM-001','worker',NULL,'missing',NULL,NULL),
                    ('excluded-order','COM-001','worker','cabinet',NULL,'missing',NULL),
                    ('foreign-visit','COM-999','worker','foreign',NULL,NULL,NULL);
            """)
            kept = sorted(row[0] for row in db.execute(f"SELECT maintenance_id FROM public.asset_maintenance WHERE {predicate}"))
            self.assertEqual(["cabinet-visit", "pole-visit", "retained-node-visit"], kept)
        # AMT uses the same catalogue-driven sequence discovery, with no hardcoded new sequence list.
        self.assertEqual([], module["unsafe_sequences"]({"asset_maintenance_id_seq": (1000000, True)},
                                                      {"asset_maintenance_id_seq": 1000000}))
        self.assertEqual(1, len(module["unsafe_sequences"]({"asset_maintenance_id_seq": (999999, True)},
                                                         {"asset_maintenance_id_seq": 1000000})))


    def test_work_order_targets_keep_parent_closure_and_deleted_node_identity(self):
        module = runpy.run_path(str(Path(__file__).resolve().parents[1] / "copy_dev_to_supabase.py"))
        plan = module["PLAN"]
        tables = [table for table, _, _ in plan]
        self.assertGreater(tables.index("work_order_asset_target"), tables.index("work_order"))
        self.assertGreater(tables.index("work_order_asset_target"), tables.index("iot_node_identity"))
        predicate, order = {table: (predicate, order) for table, predicate, order in plan}["work_order_asset_target"]
        self.assertEqual("work_order_id, position", order)
        with sqlite3.connect(":memory:") as db:
            db.execute("ATTACH DATABASE ':memory:' AS public")
            db.executescript("""
                CREATE TABLE public.electrical_cabinet(cabinet_id TEXT, commune_id TEXT);
                CREATE TABLE public.iot_node_identity(node_id TEXT, commune_id TEXT);
                CREATE TABLE public.work_order(work_order_id TEXT, commune_id TEXT);
                CREATE TABLE public.work_order_asset_target(work_order_id TEXT, position INT,
                    commune_id TEXT, cabinet_id TEXT, node_id TEXT);
                INSERT INTO public.electrical_cabinet VALUES ('cabinet','COM-001'),('foreign','COM-999');
                INSERT INTO public.iot_node_identity VALUES ('deleted','COM-001'),('foreign-node','COM-999');
                INSERT INTO public.work_order VALUES ('order','COM-001');
                INSERT INTO public.work_order_asset_target VALUES
                    ('order',0,'COM-001','cabinet',NULL),('order',1,'COM-001',NULL,'deleted'),
                    ('order',2,'COM-001','missing',NULL),('order',3,'COM-001','foreign',NULL),
                    ('missing',0,'COM-001','cabinet',NULL),('order',4,'COM-001',NULL,'missing'),
                    ('order',5,'COM-001',NULL,'foreign-node'),('foreign',0,'COM-999','foreign',NULL);
            """)
            kept = list(db.execute(f"SELECT work_order_id, position FROM public.work_order_asset_target WHERE {predicate} ORDER BY {order}"))
            self.assertEqual([("order", 0), ("order", 1)], kept)
