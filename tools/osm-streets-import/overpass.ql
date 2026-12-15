/* Named roads inside a bounding box (south,west,north,east). {{BBOX}} is replaced by the scripts. */
[out:json][timeout:120];
(
  way["highway"~"^(primary|secondary|tertiary|residential|unclassified|living_street|service|pedestrian|track)$"]["name"]({{BBOX}});
);
out geom;
