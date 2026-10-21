# The game's C# side calls TelemetryBridge by name through JNI; nothing in Java
# references it, so keep it whole or a minified release cannot find it (and the
# game would quietly send nothing). ManagedException's name is what Crashlytics
# shows for every C# non-fatal.
-keep class in.vickyapp.carromguys.telemetry.** { *; }
