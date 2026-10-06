# The game's C# side calls CallAudio by name through JNI; nothing in Java
# references it, so keep it whole or a minified release cannot find it.
-keep class in.vickyapp.carromguys.voice.** { *; }

# LiveKit's WebRTC (libwebrtc.jar from the LiveKit package, repackaged under
# livekit.org.*) is driven from native code through JNI, so nothing in Java
# refers to most of it: R8 strips it from a minified release and voice fails
# there only. A plain .jar cannot carry its own keep rules; these are them.
-keep class livekit.org.webrtc.** { *; }
-keep class livekit.org.jni_zero.** { *; }
-dontwarn livekit.org.**
