# CANary

A read-only Windows diagnostic tool for the OBDLink EX. This v0.1 foundation checks adapter identity and looks for CAN replies to the standard supported-parameters query. It does not read or clear fault codes, identify the VIN or monitor sensors yet.

## Run on Windows 11 x64

Use a .NET 10 or later SDK with .NET 10 Desktop Runtime. From the repository root run

```powershell
dotnet restore --source https://api.nuget.org/v3/index.json
dotnet run --no-restore --project src/CANary.App
```

Select **Simulator** and click **Connect**. Healthy shows two synthetic CAN responders. Partial preserves one valid responder. Try WrongAdapter, NoResponse, BadFrame, Unplugged and Slow to exercise failures and cancellation.

For an actual connection, install the [EX driver](https://www.obdlink.com/support/ex/) and follow the manufacturer's setup instructions. Close other scan tools. Choose **OBDLink EX**, select the EX's COM port and click **Connect**. The app sends identification commands to the selected port, so verify it belongs to the EX. Only a verified adapter receives configuration and the supported-parameters request. The screen shows the last handshake. Disconnect to release the port before retrying.

This build targets factory 115200 baud and ISO 15765 CAN responses. It has not been verified against a physical adapter. Automatic discovery, reconnection and full diagnostic scans are outside this initial connection check.

## Test

```powershell
dotnet test --no-restore
```

The tests run offline after restore and never open a serial port. See the [release specification](https://github.com/seethesaenz/CANary/issues/1) and [acceptance criteria](https://github.com/seethesaenz/CANary/issues/11) for the remaining milestones.
