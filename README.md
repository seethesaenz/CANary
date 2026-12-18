# CANary

A read-only Windows diagnostic tool for the OBDLink EX. This v0.1 foundation checks adapter identity and looks for CAN replies to the standard supported-parameters query. It does not read or clear fault codes, identify the VIN or monitor sensors yet.

## Run on Windows 11 x64

Use a .NET 10 or later SDK with .NET 10 Desktop Runtime. From the repository root run

```powershell
dotnet restore --source https://api.nuget.org/v3/index.json
dotnet run --no-restore --project src/CANary.App
```

Select **Simulator** and click **Connect**. Healthy shows two synthetic CAN responders. Partial preserves one valid responder. Try WrongAdapter, NoResponse, BadFrame, Unplugged and Slow to exercise failures and cancellation.

For an actual connection, install the [EX driver](https://www.obdlink.com/support/ex/) and follow the manufacturer's setup instructions. Close other scan tools. At launch CANary looks for active FTDI ports. It automatically checks a sole candidate only if Windows labels it as an EX or a previous check succeeded for that device. CANary remembers a hash of the last device instance under `HKCU\Software\CANary`.

For a generic FTDI label or multiple adapters, choose **OBDLink EX**, verify the EX's COM port in Device Manager and click **Connect**. Only a verified adapter receives setup commands and the supported-parameters request. Cancel stops a pending check. Each check releases the port when it finishes.

This build targets the Windows FTSER2K driver, factory 115200 baud and ISO 15765 CAN responses. It has not been verified against a physical adapter. Persistent connections, automatic recovery and full diagnostic scans are outside this initial connection check.

## Test

```powershell
dotnet test --no-restore
```

The tests run offline after restore and never open a serial port. See the [release specification](https://github.com/seethesaenz/CANary/issues/1) and [acceptance criteria](https://github.com/seethesaenz/CANary/issues/11) for the remaining milestones.
