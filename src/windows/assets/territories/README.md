# Christchurch territory boundaries

Source: [LINZ NZ Suburbs and Localities](https://data.linz.govt.nz/layer/113764-nz-suburbs-and-localities/), retrieved 5 September 2026 from its [published polygon service](https://services.arcgis.com/xdsHIIxuCWByZiCB/ArcGIS/rest/services/LINZ_NZ_Suburbs_and_Localities/FeatureServer/0).

Copyright Toitū Te Whenua Land Information New Zealand. Licensed for reuse under [Creative Commons Attribution 4.0 International](https://creativecommons.org/licenses/by/4.0/).

The snapshot uses `type='Suburb' AND major_name='Christchurch' AND territorial_authority LIKE '%Christchurch%'`, returns WGS84 coordinates at six decimal places, and contains 88 features. These are administrative locality boundaries, not a claim that all neighbourhood identities have official borders. Lyttelton and Akaroa are outside this initial major-name group.

`christchurch.geojson` is the pinned server boundary source. `tools/prepare-territory-assets.py` simplifies the display copy and normalises ring winding. Display geometry must never be used to authorise a vote. The data version is `linz-christchurch-2026-09-05`; upgrades require an explicit migration.
