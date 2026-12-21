# faults-tr.geojson

Active fault traces for Türkiye and its surroundings, used by the "Fay hatları / Fault lines" map layer
(`wwwroot/js/faults.js`).

- **Source:** GEM Global Active Faults Database (GEM GAF-DB), GEM Foundation,
  <https://github.com/GEMScienceTools/gem-global-active-faults>, file
  `geojson/gem_active_faults_harmonized.geojson`, commit `56816508ad92fd6846dad1163b1c8c01376a2cd1`
  (downloaded 2026-12-21). In this area the traces come from the EMME and SHARE catalogues and Bird (2003).
- **Citation:** Styron, R., and Pagani, M. (2020). The GEM Global Active Faults Database.
  *Earthquake Spectra*, 36(1_suppl), 160–180. doi:10.1177/8755293020944182
- **Licence:** Creative Commons Attribution-ShareAlike 4.0 International (CC BY-SA 4.0),
  <https://creativecommons.org/licenses/by-sa/4.0/>, as stated in the repository's `LICENSE.txt`.
  This file is an adaptation and is shared under the same licence. The map shows
  "Fay hatları: GEM GAF-DB (CC BY-SA 4.0)" while the layer is on.

## Changes from the original

Made with `tools/faults_tr.py` (tolerance 0.002°):

1. Clipped to longitude 24–46, latitude 34–44 (Liang–Barsky, lines cut at the box edge).
2. Simplified with Douglas–Peucker, tolerance 0.002° (about 200 m), coordinates rounded to 0.001°.
3. Only `name` and `slip_type` kept; all other attributes removed. The source has no fault names in
   this area, so the popup shows "Aktif fay / Active fault" and the slip type.

Result: 560 features, 112 KB, about 20 KB gzipped. Positions are approximate; for illustration only.
