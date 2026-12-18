# CANary

A read-only Windows diagnostic tool for the OBDLink EX. This v0.2 build performs a one-time standard OBD-II scan over CAN. It cannot clear codes, change vehicle settings or run active tests.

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

Results live in memory. Switching modes, choosing a different scenario or starting another scan clears them.

For an actual connection, install the [EX driver](https://www.obdlink.com/support/ex/) and follow the manufacturer's setup instructions. Close other scan tools. At launch CANary looks for active FTDI ports. It automatically checks a sole candidate only if Windows labels it as an EX or a previous check succeeded for that device. CANary remembers a hash of the last device instance under `HKCU\Software\CANary`.

For a generic FTDI label or multiple adapters, choose **OBDLink EX**, verify the EX's COM port in Device Manager and click **Scan**. After verifying the adapter, CANary requests supported parameters, then reads standard diagnostic services. Cancel stops a pending scan. Each scan releases the port when it finishes.

This build targets the Windows FTSER2K driver, factory 115200 baud and ISO 15765 CAN responses. It has not been verified against a physical adapter. Continuous monitoring, history, recording and Ford-specific requests belong to later milestones.

## Test

```powershell
dotnet test --no-restore
```

The tests run offline after restore and never open a serial port. See the [release specification](https://github.com/seethesaenz/CANary/issues/1) and [acceptance criteria](https://github.com/seethesaenz/CANary/issues/11) for the remaining milestones.
