# Map data

The photo map and place names work without asking any outside service. Everything they need ships with the
server in this folder and is built from public data by `scripts/map/build-map-data.mjs`.

| File | Holds | Source |
| --- | --- | --- |
| `outlines.tiles` | Land, lakes, rivers, and borders as vector tiles | [Natural Earth](https://www.naturalearthdata.com/) 1:10m, public domain |
| `labels.tiles` | Names of towns as vector tiles | [GeoNames](https://www.geonames.org/), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) |
| `places.tsv.gz`, `regions.tsv.gz`, `countries.tsv.gz` | Towns with more than 500 people, and the regions and countries they are in | GeoNames, CC BY 4.0 |

The GeoNames license asks for a credit, which the map shows in its corner.

## Updating

1. Download `cities500.zip`, `admin1CodesASCII.txt`, and `countryInfo.txt` from
   <https://download.geonames.org/export/dump/>, and the 1:10m `land`, `lakes`, `rivers_lake_centerlines`,
   `admin_0_boundary_lines_land`, and `admin_1_states_provinces_lines` files from Natural Earth.
2. Unpack them into one folder.
3. Run `node scripts/map/build-map-data.mjs <folder>` after `pnpm install`.
