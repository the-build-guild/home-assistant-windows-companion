# Extended sensors

Version 0.2 adds a native Sensors view and a catalog of 43 readings. A supported reading has a value, unit, source, availability status and measurement timestamp. Unsupported values are null/unavailable, never guessed from a related device or replaced with zero. MQTT and direct sensor attributes include source, sensor_status and collected_at.

| Family | Readings | Provider |
| --- | --- | --- |
| Core | Battery %, AC, charging, CPU utilization, logical CPUs, uptime, session connection, last update/command | Native Windows APIs |
| Memory | Usage %, physical capacity, used and available GB | Native Windows APIs |
| System disk | Free/total GB, used %, temperature | Windows volume/storage query APIs |
| Network | Aggregate receive/send bytes per second on active physical Ethernet/Wi-Fi interfaces | Windows interface counters |
| Battery detail | Full/design/remaining Wh, full/design capacity health %, voltage, charge/discharge W, cycle count | Windows battery WMI, when reported |
| Processor | Reported MHz and physical cores | Windows WMI |
| Activity | Disk read/write bytes/s across all disks, busiest GPU 3D engine %, total dedicated GPU memory MB | Windows performance providers |
| Additional storage | Reported wear % | Windows storage reliability provider, when supported |
| ACPI | Thermal-zone temperature | Windows ACPI; this is explicitly not assumed to be CPU core temperature |
| Advanced, opt-in | CPU package/GPU/motherboard temperatures, CPU/GPU reported power, fastest system/GPU fan RPM | An installed LibreHardwareMonitor WMI provider |

Windows commonly does not expose CPU/GPU temperatures or fan RPM through its standard battery/system APIs. This version can read an existing local LibreHardwareMonitor provider after explicit permission. It does not bundle, install, enable or download a kernel driver. Its information button opens the [upstream project](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor). Any future integrated driver must have separate source/version/signature review, explicit installation consent, compatibility validation and uninstall support, tracked in issue #4.

## Interpretation

- GB/MB use decimal units; battery capacity/rates and voltage are converted from the Windows milli-units to Wh/W/V.
- Battery capacity health is full-charge capacity divided by design capacity, not a medical-style diagnosis or a guarantee of remaining lifespan. It is unavailable when either input is missing.
- Remaining time is Windows' estimate while on battery. CPU clock is the value reported by Windows, which may differ from instantaneous per-core turbo frequency.
- Network rates are deltas between samples. The first sample, counter reset, interface change or invalid elapsed time is unavailable. Common virtual/tunnel adapters are excluded to reduce double counting; unusual adapters may need future filtering.
- GPU utilization is the busiest aggregated 3D engine; it is not total load across every possible video/compute engine. Integrated GPUs can validly report zero dedicated memory.
- Disk temperature uses the Windows storage temperature descriptor and its documented not-reported sentinel. Composite temperature is preferred. Multi-disk spanned system volumes are not assigned an arbitrary physical-disk temperature.
- Fan/power selection is deliberately conservative and provider-dependent. Unsupported hardware, absent provider, missing privileged access and stopped providers remain unavailable. No reading is manufactured to fill a dashboard.

## Reliability and privacy

Native battery/CPU/memory/network sampling remains in the service. WMI/storage/advanced work runs in a separate SensorHost process. The service imposes a ten-second process deadline, bounded output and stale-data expiry. The helper emits completed provider frames so a later slow provider does not discard earlier valid results. A stale optional sample cannot become fresh merely because the battery heartbeat continues.

The helper receives only an advanced-read permission flag, not HA/MQTT credentials. Device serials, raw WMI instance names, network adapter identifiers, process inventory and raw hardware-provider identifiers are not published or logged. Core telemetry continues if a helper/provider fails. Revoking advanced permission masks its values immediately on the next native service sample.

## Validation

Automated coverage includes unit conversions/sentinels, invalid and nonfinite readings, storage descriptor bounds/signed Celsius, network counter resets, hardware type selection, stale samples, permission revocation, missing probe, malformed output and forced probe timeout. Live Windows probing confirmed native disk temperature, battery details, CPU clock/core information and available GPU/disk activity counters without a new driver. Compatibility with an actual advanced provider and every fan/GPU model remains a separate acceptance check.

References: [Windows storage temperature descriptor](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/ntddstor/ns-ntddstor-_storage_temperature_data_descriptor), [LibreHardwareMonitor upstream](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor).
