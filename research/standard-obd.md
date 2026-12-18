# What a read-only standard OBD-II scan can report

Discover support **per responding module and service**. Classic [SAE J1979] covers emissions diagnostics. A successful scan cannot establish coverage of ABS, airbags or other enhanced diagnostics. [OBDonUDS] uses a separate service definition. Verify the protocol before applying this table.

## Read-only requests

Numbers are hexadecimal. Support varies by vehicle. Exclude `04` (clear stored data) and `08` (control systems or tests) from discovery and scanning. [ELM327, p. 33][elm]

| Service | What to report when supported | Evidence |
| --- | --- | --- |
| `01` | Live parameter IDs (PIDs) such as coolant temperature (`05`) and engine speed (`0C`). | [ELM327, p. 33][elm] |
| `01 01`, `01 41` | The first gives malfunction indicator lamp status, stored DTC count and readiness since codes were cleared. The second reports this drive cycle. Keep monitor support or enablement separate from completion. | [BAR §C][bar], [ELM327, p. 36][count], [CARB, pp. 21–23][ready], [python-OBD][pids] |
| `02` | Freeze frame by frame number. PID `02` identifies the triggering DTC. A valid `0000` here means no saved frame. Associate captured values only with their frame. | [CARB, p. 29][frame] |
| `03`, `07`, `0A` | Stored (confirmed), pending and permanent DTCs respectively. Preserve each status even when the code repeats. The vehicle clears permanent codes after verifying the fault has gone away. | [ELM327, pp. 33–36][elm], [CARB, pp. 30–31][tests], [BAR §C][bar] |
| `06`, legacy `05` | Existing monitor results with monitor and test IDs, measured values and applicable limits. Oxygen sensor results use `05` on older non-CAN implementations and `06` on CAN. | [CARB, p. 30][tests], [OBDLink monitor guide][mon] |
| `09` | Information types include VIN (`02`), calibration ID (`04`), calibration verification number (`06`) and ECU name (`0A`). Omit VINs from shared traces. | [CARB, p. 31][info] |

The CARB tables are a draft heavy-duty reporting example. Use them to identify fields. [ISO 15031-5] explains why applicability depends on the vehicle and market.

## Discovery and missing data

1. Preserve source headers. A single request can yield interleaved CAN replies from IDs such as `7E8` and `7E9`. Reassemble each source separately. Use the address as a label if the ECU name is unavailable. [ELM327, pp. 43–45][headers]
2. For each valid `41 00` response to `01 00`, read four support bytes for PIDs `01` through `20`. Follow advertised continuation bits to `01 20`, `01 40` and so on. Discover other services independently, including CAN monitor IDs via `06 00` and information types via `09 00`. [ELM327, p. 33][elm], [python-OBD command definitions][commands] and [discovery loop][loop]
3. A clear support bit means unsupported for that respondent. Only a complete, valid empty result warrants “no codes” for that status and source. Report rejected, malformed or incomplete replies separately. A response pending message means wait. Adapter `NO DATA` leaves the request unanswered because timing or filters may hide a reply. [ELM327, p. 47][pending] and [p. 92][timeout]

## Decoding and validation

Use [ISO 15031-5] for message rules, [J1979-DA] for identifier definitions and [J2012] for code definitions and manufacturer-reserved ranges. Without a verified definition, show the identifier and leave the meaning or units unknown. [SAE requires written permission][rights] to republish its copyrighted material. Check redistribution rights before bundling tables or descriptions.

This review used public documentation and implementation examples. Before shipping, check layouts, scaling and unavailable values against the applicable licensed editions. Replay synthetic cases with two different support maps, interleaved replies, missing frames and timeouts. Compare results and polling rates with a trusted scanner on the target vehicle and adapter. No hardware was tested.

[SAE J1979]: https://saemobilus.sae.org/standards/j1979_202505-e-e-diagnostic-test-modes
[OBDonUDS]: https://saemobilus.sae.org/standards/j1979-2_202104-e-e-diagnostic-test-modes-obdonuds
[ISO 15031-5]: https://www.iso.org/standard/66368.html
[J1979-DA]: https://saemobilus.sae.org/standards/j1979da_202510-j1979-da-digital-annex-e-e-diagnostic-test-modes
[J2012]: https://saemobilus.sae.org/standards/j2012_202509-diagnostic-trouble-code-definitions
[rights]: https://saemobilus.sae.org/help/faqs
[bar]: https://www.bar.ca.gov/obd-test-reference
[mon]: https://support.obdlink.com/support/solutions/articles/43000712521-get-started-with-monitors
[elm]: https://elmelectronics.com/wp-content/uploads/2020/05/ELM327DSL.pdf#page=33
[count]: https://elmelectronics.com/wp-content/uploads/2020/05/ELM327DSL.pdf#page=36
[headers]: https://elmelectronics.com/wp-content/uploads/2020/05/ELM327DSL.pdf#page=43
[pending]: https://elmelectronics.com/wp-content/uploads/2020/05/ELM327DSL.pdf#page=47
[timeout]: https://elmelectronics.com/wp-content/uploads/2020/05/ELM327DSL.pdf#page=92
[ready]: https://ww2.arb.ca.gov/sites/default/files/classic/msprog/hdim/meetings/20191108_workgroup/hdim_obd_specs_tables.pdf#page=21
[frame]: https://ww2.arb.ca.gov/sites/default/files/classic/msprog/hdim/meetings/20191108_workgroup/hdim_obd_specs_tables.pdf#page=29
[tests]: https://ww2.arb.ca.gov/sites/default/files/classic/msprog/hdim/meetings/20191108_workgroup/hdim_obd_specs_tables.pdf#page=30
[info]: https://ww2.arb.ca.gov/sites/default/files/classic/msprog/hdim/meetings/20191108_workgroup/hdim_obd_specs_tables.pdf#page=31
[pids]: https://github.com/brendan-w/python-OBD/blob/a378bdd81d58c67d08050e4244173a9a7dbda73d/obd/commands.py#L53-L122
[commands]: https://github.com/brendan-w/python-OBD/blob/a378bdd81d58c67d08050e4244173a9a7dbda73d/obd/commands.py#L178-L285
[loop]: https://github.com/brendan-w/python-OBD/blob/a378bdd81d58c67d08050e4244173a9a7dbda73d/obd/obd.py#L103-L136
