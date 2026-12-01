<script setup lang="ts">
// Nghia vu giay phep: Open-Meteo (CC BY 4.0: ghi nguon, link giay phep, noi ro da xu ly), World Air Quality Index Project
// (ghi ca co quan moi truong goc cua tram). OpenStreetMap da ghi trong control attribution cua Leaflet (mapController.ts).
// Co y KHONG viet ten viet tat cua du an chi so AQI: lan quet bi mat tren bundle dung chinh chuoi do (frontend-design §15.5).
// Chuoi co dinh trong ma, khong co du lieu server.
</script>

<template>
  <footer class="site-footer" aria-label="Data sources">
    <p>
      Data sources:
      <a href="https://open-meteo.com/" target="_blank" rel="noopener noreferrer">Open-Meteo</a>, licensed under
      <a href="https://creativecommons.org/licenses/by/4.0/" target="_blank" rel="noopener noreferrer">CC BY 4.0</a>;
      World Air Quality Index Project (<a href="https://aqicn.org" target="_blank" rel="noopener noreferrer">aqicn.org</a>)
      and the originating environmental protection agencies of each monitoring station.
    </p>
    <p>Values are processed by EnviroWatch: rounded for display, aggregated in history charts and classified into levels.</p>
    <p>
      Wind direction, fire hotspots and noise levels are always simulated. In simulated mode, or when a source is
      unavailable, other values are simulated too; the source label on each reading shows where it came from.
    </p>
  </footer>
</template>

<style scoped>
/* --muted #5f6b7a tren --bg #f4f7fa: 5,05:1; link --brand #1f3864 tren --bg: 10,80:1 (WCAG AA can >= 4,5:1). */
.site-footer {
  max-width: 1180px;
  margin: 0 auto;
  padding: 14px 24px 24px;
  font-size: 12px;
  color: var(--muted);
  border-top: 1px solid var(--line);
}

.site-footer p {
  margin: 0 0 4px;
}

.site-footer a {
  color: var(--brand);
  text-decoration: underline;
}

@media (max-width: 820px) {
  .site-footer {
    padding-left: 16px;
    padding-right: 16px;
  }
}
</style>
