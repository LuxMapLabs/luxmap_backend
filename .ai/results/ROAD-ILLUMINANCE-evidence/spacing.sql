BEGIN READ ONLY;
\echo == 1. spacing per segment (EPSG:3405 chainage)
WITH c AS (
  SELECT r.segment_id, r.road_class, r.commune_id seg_commune, p.pole_id, p.commune_id, p.data_source,
    ST_LineLocatePoint(ST_Transform(r.geom,3405),ST_Transform(p.geom,3405))*ST_Length(ST_Transform(r.geom,3405)) ch,
    ST_Distance(ST_Transform(r.geom,3405),ST_Transform(p.geom,3405)) off
  FROM road_segment r JOIN pole p USING (segment_id) WHERE r.geom IS NOT NULL AND p.geom IS NOT NULL),
g AS (SELECT *, ch - lag(ch) OVER (PARTITION BY segment_id ORDER BY ch, length(pole_id), pole_id) gap FROM c),
a AS (SELECT segment_id, (max(ch)-min(ch))/nullif(count(*)-1,0) d, count(*) n FROM c GROUP BY 1)
SELECT g.segment_id, string_agg(DISTINCT g.data_source, ',') src, a.n, round(a.d::numeric,2) d_mean,
  round(min(gap)::numeric,2) gap_min, round(max(gap)::numeric,2) gap_max,
  round((max(abs(gap-a.d))/nullif(a.d,0)*100)::numeric,1) max_dev_pct,
  count(*) FILTER (WHERE gap < 0.5) gaps_lt_0_5m, round(max(off)::numeric,1) max_off_m
FROM g JOIN a USING (segment_id) GROUP BY g.segment_id, a.n, a.d ORDER BY length(g.segment_id), g.segment_id;
\echo == 2. individual gaps for field segments (metres, along the line)
WITH c AS (
  SELECT r.segment_id, p.pole_id,
    ST_LineLocatePoint(ST_Transform(r.geom,3405),ST_Transform(p.geom,3405))*ST_Length(ST_Transform(r.geom,3405)) ch
  FROM road_segment r JOIN pole p USING (segment_id) WHERE r.geom IS NOT NULL AND p.geom IS NOT NULL AND p.data_source='field'),
g AS (SELECT segment_id, pole_id, ch, ch - lag(ch) OVER (PARTITION BY segment_id ORDER BY ch, length(pole_id), pole_id) gap FROM c)
SELECT segment_id, string_agg(round(gap::numeric,1)::text, ' ' ORDER BY ch) gaps FROM g WHERE gap IS NOT NULL GROUP BY 1 ORDER BY length(segment_id),1;
\echo == 3. segments carrying poles of another commune
SELECT r.segment_id, r.road_class, r.commune_id, string_agg(DISTINCT p.commune_id, ',') pole_communes, count(*) poles
FROM road_segment r JOIN pole p USING (segment_id) GROUP BY 1,2,3 HAVING bool_or(p.commune_id <> r.commune_id);
\echo == 4. road classes, poles without exactly one in-service fitting, lamp_count
SELECT road_class, count(*) FROM road_segment GROUP BY 1;
SELECT n_active, count(*) poles FROM (SELECT p.pole_id, count(f.fixture_id) n_active FROM pole p LEFT JOIN fixture f ON f.pole_id=p.pole_id AND f.removed_date IS NULL GROUP BY 1) x GROUP BY 1;
\echo == 5. poles with a GPS reported by a pole GPS order
SELECT count(*) targets, count(reported_lat) reported, count(reported_accuracy_m) with_accuracy,
  round(min(reported_accuracy_m)::numeric,1) min_acc, round((percentile_cont(0.5) WITHIN GROUP (ORDER BY reported_accuracy_m))::numeric,1) median_acc, round(max(reported_accuracy_m)::numeric,1) max_acc
FROM work_order_pole_target;
ROLLBACK;
