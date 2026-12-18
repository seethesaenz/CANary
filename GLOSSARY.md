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
