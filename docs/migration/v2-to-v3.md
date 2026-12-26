# SkyCD migration guide for v2 catalogs

Open saved legacy `.scd`, `.cscd`, or `.ascd` catalogs in SkyCD v3 with the Legacy SkyCD file format plugin, then save them in the current catalog format.

If you can still access the catalog in SkyCD v2, use Save As to create a legacy catalog file first. SkyCD v3 has no direct `data.db` migration command.

Legacy binary plugins require a port to the v3 SkyCD SDK before they can be used in v3.
