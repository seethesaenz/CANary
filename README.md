# CANary

A read-only Windows diagnostic tool for the OBDLink EX. This v0.5 preview adds Ford identification and a module explorer to standard OBD-II scans, monitoring and history. It cannot clear codes, change vehicle settings or run active tests.

## Run on Windows 11 x64

Use a .NET 10 or later SDK with .NET 10 Desktop Runtime. From the repository root run

```powershell
dotnet restore --source https://api.nuget.org/v3/index.json
dotnet run --no-restore --project src/CANary.App
```

Select **Simulator**, choose **Misfire** and click **Scan**. Look for P0302 under Stored and Pending on 7E8 and P0700 under Permanent on 7E9. Select **Freeze frame** to see the conditions captured for P0302. Compare **Healthy**, **Partial** and **Interrupted** to see how missing data affects coverage. The remaining scenarios exercise connection failures and cancellation.

- **Fault codes** keeps stored, pending and permanent results separate by module. Only a few descriptions are bundled. Other codes appear by identifier.
- **Freeze frame** reads standard frame zero and its supported parameters per responding module.
- **Snapshot** queries advertised standard parameters and reports common measurements and readiness. Unknown encodings appear as hexadecimal data.
- **Monitors** reads existing test values, scaling identifiers and limits in hexadecimal. CANary does not judge pass or fail from unscaled data.
- **Vehicle** includes the VIN, calibration details and ECU name when available. Keep this view and the adapter exchange private.
- **Coverage** lists missing, unsupported, invalid and undecoded results. A complete scan describes standard requests only. It does not establish the health of other modules.

## Module explorer

Choose **Simulator → Ford → Scan → Modules** to try the synthetic Ford identification scenario. Expand a module for its readings and private replies. Open a saved scan in **History → Module explorer** for the same view offline. The F-150 idle CSV contains sensor samples only and cannot supply missing module identities.

Automatic scans use standard requests only. With **OBDLink EX** selected, check **Include Ford software ID reads** before clicking **Scan** to try experimental discovery. On a matching 2015 F-150 4WD 2.7L VIN, the scanner checks the detected CAN protocol before requesting software IDs at selected addresses. It keeps standard results on an identification failure. Fault counts represent standard records by source and status. Unknown means the checks were incomplete or unavailable. See [Ford discovery and limitations](docs/ford-discovery.md).

## Live monitoring

Select **Dropout**, click **Scan**, then open **Live data** and click **Start monitoring**. Scroll to Engine speed to see missing samples break the line. Stop monitoring releases the port and freezes the display. Starting monitoring again clears the graphs.

- **EVAP** selects advertised purge command and signed vapor pressure at high priority, plus available operating conditions and fuel trims. Both charts follow the same time window. Sample ages and rates are per source. Sparse purge activity cannot establish a leak.
- **Overview** selects supported engine speed, load, coolant, vehicle speed and throttle readings. **Comprehensive** cycles through all advertised live readings including raw values. **Custom** lets you pick sensors by module, set priorities and save or load JSON profiles containing only module addresses, parameter IDs and priorities.
- High, medium and low target 10, 5 and 1 Hz respectively. Actual rates reflect valid replies over elapsed monitoring time outside confirmed outages. See the [polling and chart replay measurements](docs/polling-replay.md). Slow or missing replies reduce polling frequency. Modules sharing a parameter share the fastest selected request rate.
- Graphs show up to 60 seconds of elapsed time. Drag to pan, scroll to zoom and enable **Follow time** to resume tracking. Change display units globally or per sensor. **Reset stats** starts a new range for min, max, mean and count without clearing the graphs.
- On unexpected connection loss CANary tries to reconnect for up to 30 seconds. Automatic resume requires matching VIN data. Check the vehicle and scan again if identity cannot be verified. **Stop monitoring** cancels recovery.

## History, playback and sharing

CANary saves complete and partial scans automatically under **%LOCALAPPDATA%\\CANary\\canary.db**. This private database contains VINs and diagnostic responses. Matching VINs share a history. Simulator sessions stay separate. If identity is uncertain, choose or create a vehicle when prompted. Rename vehicles or delete individual sessions in History.

- Recording requests system wakefulness on Windows. The display may turn off. Manual sleep and system policy can interrupt recording. On resume CANary rechecks identity. History shows the interval from the last valid reading to the first verified recovery sample, including inferred boundaries in older files.
- Open a recording in History for its local diagnostic summary, channel counts and rates, fuel trims, EVAP observations and nearest matching scans. MAP minus BARO uses the same module, kPa and at most one second between inputs within one uninterrupted interval. The 10/5/1 Hz targets are provisional. Adapter latency and channel selection determine achieved rates.
- During live monitoring, **Record** includes up to the preceding 60 seconds. **Mark event** or **F8** saves a clip when idle and adds a marker while recording. Stopping monitoring releases the buffer. Unfinished recordings reopen as incomplete.
- Select **History** to review sessions. Choose sensors, play at 0.25–4× speed, scrub or zoom to a range in seconds. Statistics follow the selected range. Set a baseline before opening another session to compare scans or overlay readings by elapsed time.
- **Open file** accepts private .canary backups and paired F150-idle-YYYYMMDD-HHMMSS.csv / F150-evaluation-YYYYMMDD-HHMMSS.md files. Keep the pair together. The reader preserves the original evaluation as text and plots numeric CSV values, including measurements decoded separately during the original evaluation. The timestamp in the filename identifies the evaluation. It may differ from the exact time the idle run began. These files lack original adapter exchanges.
- Opening a file is temporary. Use **Save to history** for a separate local copy. Launch with `--offline` or a file path to skip automatic USB discovery.
- CSV and JSON sharing omit identifiers, absolute times, private notes, reports and raw responses. **Private backup** and **Sensitive JSON** can include all of these. Only a .canary backup can reopen as a complete session. Keep these files private. The backup size limit is 256 MiB before and after compression. The database retains larger sessions.

For an actual connection, install the [EX driver](https://www.obdlink.com/support/ex/) and follow the manufacturer's setup instructions. Close other scan tools. At launch CANary looks for active FTDI ports. It automatically checks a sole candidate only if Windows labels it as an EX or a previous check succeeded for that device. CANary remembers a hash of the last device instance under `HKCU\Software\CANary`.

For a generic FTDI label or multiple adapters, choose **OBDLink EX**, verify the EX's COM port in Device Manager and click **Scan**. After verifying the adapter, CANary requests supported parameters, then reads standard diagnostic services. Cancel stops a pending scan. Each scan releases the port when it finishes.

This build targets the Windows FTSER2K driver, factory 115200 baud and ISO 15765 CAN responses. Standard diagnostics have been exercised on a 2015 F-150 with an EX. The new Ford identification path has only been tested with simulated responses.

## Test

```powershell
dotnet test --no-restore
```

The tests run offline after restore and never open a serial port. See the [release specification](https://github.com/seethesaenz/CANary/issues/1) and [acceptance criteria](https://github.com/seethesaenz/CANary/issues/11) for the remaining milestones.
