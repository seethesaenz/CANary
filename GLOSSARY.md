# CANary

CANary helps vehicle owners read fault codes and inspect vehicle data through a diagnostic adapter.

## Language

**Read-only scan**:
A request for diagnostic information that leaves stored faults, vehicle settings and actuator states unchanged. Reading an existing test result and commanding a new test are different operations.

**Standard OBD-II**:
The common set of diagnostic requests and data definitions shared across makes. Each vehicle supports a subset.

**Enhanced diagnostics**:
Manufacturer-specific access to modules, faults or measurements beyond **standard OBD-II**.

**Diagnostic trouble code (DTC)**:
A code recorded by a vehicle module when it detects a fault condition. A code alone does not identify which part failed.

**Freeze frame**:
A snapshot of operating conditions saved by the vehicle when it detected a fault.

**Recording**:
A time series of live readings saved by CANary for later review.

**Recording gap**:
An interval in a **recording** when communication was lost and no new readings were collected.

**Partial connection**:
The vehicle is responding, but one or more expected modules failed to respond. Results from responding modules remain usable.

**Standard scan**:
A one-time **read-only scan** of supported **standard OBD-II** data, including an initial reading of each supported live parameter from each responding module.

**Live monitoring**:
Repeated sampling of vehicle readings started by the owner. A **recording** saves those readings for later review.

**Sensor profile**:
A reusable selection of readings and their sampling priorities for **live monitoring**.

**Stale reading**:
A previously valid reading that has missed its expected update. Its timestamp tells the owner when it was last valid.

**Module discovery**:
Identification of vehicle control modules that respond to approved read-only requests. Finding a module does not establish which readings or fault records CANary can retrieve.

**Verified reading**:
A measurement CANary can reproduce and match to an independent reference for the relevant vehicle and module configuration, with the source, units and scaling confirmed.

**Module explorer**:
A view of vehicle systems grouped by function, showing each module's identity, diagnostic coverage, fault records, readings and raw responses.

**Vehicle profile**:
The local history of one vehicle, identified by VIN or selected manually. A **sensor profile** describes what to monitor.

**Event marker**:
A timestamp the owner flags during **live monitoring** to revisit a moment and its preceding readings.

**CANary session file**:
A private, portable backup of a saved scan or **recording** that CANary can reopen offline. It includes original diagnostic responses and may contain vehicle identifiers.
