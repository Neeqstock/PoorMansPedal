package com.poormanspedal.surface

import android.content.Context
import android.os.Build
import android.os.SystemClock
import android.provider.Settings
import android.util.Log
import org.json.JSONArray
import org.json.JSONObject
import java.io.IOException
import java.io.OutputStream
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import java.net.SocketTimeoutException
import java.security.MessageDigest
import java.util.UUID
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicLong
import kotlin.math.min

/**
 * Owns the single TCP connection to the PC: dial, handshake, screen sync, touch writes,
 * ping/pong, and reconnect with backoff.
 *
 * USB is tried first at 127.0.0.1 (adb reverse), then UDP discovery, then a manual IP.
 */
class SurfaceClient(
    context: Context,
    private val listener: Listener,
) {
    interface Listener {
        fun onState(state: State, detail: String)
        fun onWelcome(serverName: String, heartbeatMs: Int)
        fun onVibrationSetting(enabled: Boolean)
        fun onScreen(screen: ScreenDefinition, definitionJson: String)
        fun onScreenCleared()
        fun onRtt(rttMs: Long)
        fun onError(code: String, message: String)
    }

    enum class State {
        IDLE,
        PROBING_USB,
        DISCOVERING,
        CONNECTING,
        HANDSHAKING,
        READY,
        RECONNECTING,
        WAITING,
        STOPPED,
    }

    private val appContext = context.applicationContext
    private val deviceId = DeviceIdentity.get(appContext)
    private val deviceName = "${Build.MANUFACTURER} ${Build.MODEL}".trim().ifBlank { "Android" }
    private val appVersion = BuildConfig.VERSION_NAME

    private val outbound = LinkedBlockingQueue<Protocol.Frame>(1024)
    private val droppedFrames = AtomicLong()

    @Volatile private var running = false
    @Volatile private var paused = false
    @Volatile private var connected = false
    @Volatile private var socket: Socket? = null
    @Volatile private var manualHost: String? = null
    @Volatile private var manualPort = Protocol.DEFAULT_PORT
    @Volatile private var fallbackHost: String? = null
    @Volatile private var fallbackPort = Protocol.DEFAULT_PORT
    @Volatile private var accessCode = ""
    @Volatile private var lastPingTimestamp = 0
    @Volatile private var lastPingSentAt = 0L

    private val supervisorLock = Any()
    private var supervisor: Thread? = null
    private var writer: Thread? = null
    private var pingThread: Thread? = null

    /**
     * Probe USB, then discovery, then the saved host. USB wins when a cable is present.
     */
    fun startAuto(
        fallbackHost: String? = null,
        fallbackPort: Int = Protocol.DEFAULT_PORT,
        accessCode: String = "",
    ) {
        this.fallbackHost = fallbackHost?.trim()?.ifBlank { null }
        this.fallbackPort = fallbackPort
        this.accessCode = accessCode
        manualHost = null
        paused = false
        running = true
        ensureSupervisor()
    }

    /** Connect to a specific PC (manual IP or 127.0.0.1 for USB). */
    fun connect(host: String, port: Int = Protocol.DEFAULT_PORT, accessCode: String) {
        manualHost = host.trim()
        manualPort = port
        this.accessCode = accessCode
        paused = false
        running = true
        ensureSupervisor()

        // Abort any in-flight attempt so the new target takes effect immediately.
        closeSocket()
        supervisor?.interrupt()
    }

    fun stop() {
        running = false
        paused = true
        connected = false
        closeSocket()
        supervisor?.interrupt()
        stopPing()
        stopWriter()
        outbound.clear()
        listener.onState(State.STOPPED, "Stopped")
    }

    /** Fire-and-forget touch batch from the UI thread. */
    fun sendTouch(samples: List<TouchSample>) {
        if (!connected || samples.isEmpty()) return
        enqueue(Protocol.Frame(Protocol.TYPE_TOUCH, Protocol.encodeTouchBatch(samples)))
    }

    fun sendResize(width: Int, height: Int, densityDpi: Int) {
        if (!connected) return

        val json = JSONObject().apply {
            put("w", width)
            put("h", height)
            put("densityDpi", densityDpi)
        }
        enqueue(Protocol.Frame(Protocol.TYPE_RESIZE, Protocol.jsonBytes(json)))
    }

    fun droppedFrameCount(): Long = droppedFrames.get()

    private fun ensureSupervisor() {
        synchronized(supervisorLock) {
            if (supervisor?.isAlive == true) return

            supervisor = Thread({ supervisorLoop() }, "surface-supervisor").apply {
                isDaemon = true
                start()
            }
        }
    }

    private fun supervisorLoop() {
        var backoff = 100L

        while (running && !paused) {
            try {
                attemptOnce()
                backoff = 100L
            } catch (_: InterruptedException) {
                if (!running) break
                backoff = 100L
            } catch (e: Exception) {
                if (!running || paused) break
                Log.w(TAG, "Surface connection failed", e)
                listener.onState(State.RECONNECTING, e.message ?: e.javaClass.simpleName)
            } finally {
                closeConnection()
            }

            if (!running || paused) break

            val jitter = 0.8 + Math.random() * 0.4
            try {
                Thread.sleep((backoff * jitter).toLong().coerceAtLeast(50L))
            } catch (_: InterruptedException) {
                if (!running) break
                backoff = 100L
                continue
            }

            backoff = min(backoff * 2, 2000L)
        }
    }

    private fun attemptOnce() {
        val host = manualHost
        if (!host.isNullOrBlank()) {
            runConnection(host, manualPort, if (isLoopback(host)) "usb" else "wifi")
            return
        }

        listener.onState(State.PROBING_USB, "127.0.0.1:${Protocol.DEFAULT_PORT}")
        try {
            runConnection("127.0.0.1", Protocol.DEFAULT_PORT, "usb")
            return
        } catch (e: IOException) {
            if (!running || paused) throw e
            Log.i(TAG, "USB probe failed: ${e.message}")
        }

        listener.onState(State.DISCOVERING, "UDP ${Protocol.DISCOVERY_PORT}")
        val found = Discovery.discover(2000)
        if (found != null) {
            runConnection(found.ip, found.port, "wifi")
            return
        }

        val saved = fallbackHost
        if (!saved.isNullOrBlank()) {
            runConnection(saved, fallbackPort, if (isLoopback(saved)) "usb" else "wifi")
            return
        }

        listener.onState(State.WAITING, "No PC found — enter its IP")
        Thread.sleep(1500)
    }

    private fun runConnection(host: String, port: Int, transport: String) {
        listener.onState(State.CONNECTING, "$host:$port")

        val newSocket = Socket()
        newSocket.tcpNoDelay = true
        newSocket.keepAlive = true
        newSocket.connect(InetSocketAddress(host, port), CONNECT_TIMEOUT_MS)
        socket = newSocket
        newSocket.soTimeout = HANDSHAKE_TIMEOUT_MS
        listener.onState(State.HANDSHAKING, host)

        val output = newSocket.getOutputStream()
        val input = newSocket.getInputStream()
        val metrics = appContext.resources.displayMetrics

        val hello = JSONObject().apply {
            put("protocol", Protocol.VERSION)
            put("deviceId", deviceId)
            put("deviceName", deviceName)
            put("screenW", metrics.widthPixels)
            put("screenH", metrics.heightPixels)
            put("densityDpi", metrics.densityDpi)
            put("transport", transport)
            put("accessCode", accessCode)
            put("knownScreens", JSONArray())
            put("appVersion", appVersion)
        }
        Protocol.writeFrame(output, Protocol.TYPE_HELLO, Protocol.jsonBytes(hello))

        val first = Protocol.readFrame(input) ?: throw IOException("Server closed during handshake")
        when (first.type) {
            Protocol.TYPE_ERROR -> {
                val error = Protocol.json(first.payload)
                paused = true
                listener.onError(
                    error.optString("code", "error"),
                    error.optString("message", "Connection rejected"),
                )
                listener.onState(State.WAITING, "Connection rejected")
                return
            }

            Protocol.TYPE_WELCOME -> {
                val welcome = Protocol.json(first.payload)
                listener.onWelcome(
                    welcome.optString("serverName", "PC"),
                    welcome.optInt("heartbeatMs", 1000),
                )
                listener.onVibrationSetting(welcome.optBoolean("vibrateWhilePressed", false))
            }

            else -> throw IOException("Unexpected handshake frame: 0x${first.type.toString(16)}")
        }

        newSocket.soTimeout = 0
        outbound.clear()
        connected = true
        listener.onState(State.READY, "$host:$port · $transport")

        startWriter(output)
        startPing()

        try {
            while (running && !paused) {
                val frame = Protocol.readFrame(input) ?: break
                handleFrame(frame)
            }
        } finally {
            connected = false
            try {
                newSocket.close()
            } catch (_: IOException) {
            }
            stopPing()
            stopWriter()
        }

        if (running && !paused) throw IOException("Connection closed")
    }

    private fun handleFrame(frame: Protocol.Frame) {
        when (frame.type) {
            Protocol.TYPE_SCREEN_SET -> {
                val message = Protocol.json(frame.payload)
                val screen = ScreenParser.parseScreenSet(message) ?: return
                val definitionJson = message.optJSONObject("definition")?.toString() ?: return

                listener.onScreen(screen, definitionJson)

                val ack = JSONObject().apply {
                    put("screenId", screen.id)
                    put("rev", screen.rev)
                }
                enqueue(Protocol.Frame(Protocol.TYPE_SCREEN_ACK, Protocol.jsonBytes(ack)))
            }

            Protocol.TYPE_SCREEN_CLEAR -> listener.onScreenCleared()
            Protocol.TYPE_CLIENT_SETTINGS ->
                listener.onVibrationSetting(Protocol.json(frame.payload).getBoolean("vibrateWhilePressed"))

            Protocol.TYPE_PONG -> {
                val timestamp = Protocol.decodePing(frame.payload) ?: return
                if (timestamp == lastPingTimestamp) {
                    val sentAt = lastPingSentAt
                    if (sentAt > 0L) {
                        listener.onRtt(SystemClock.elapsedRealtime() - sentAt)
                    }
                }
            }

            Protocol.TYPE_ERROR -> {
                val error = Protocol.json(frame.payload)
                paused = true
                listener.onError(
                    error.optString("code", "error"),
                    error.optString("message", "Server error"),
                )
                listener.onState(State.WAITING, "Server error")
            }

            else -> Unit
        }
    }

    private fun enqueue(frame: Protocol.Frame) {
        if (outbound.offer(frame)) return

        droppedFrames.incrementAndGet()
        outbound.poll()
        outbound.offer(frame)
    }

    private fun startWriter(output: OutputStream) {
        stopWriter()

        writer = Thread({
            try {
                while (running && !paused) {
                    val frame = outbound.poll(1, TimeUnit.SECONDS) ?: continue
                    Protocol.writeFrame(output, frame.type, frame.payload)
                }
            } catch (_: InterruptedException) {
            } catch (e: Exception) {
                if (running && !paused) {
                    Log.w(TAG, "Surface writer failed", e)
                    closeSocket()
                }
            }
        }, "surface-writer").apply {
            isDaemon = true
            start()
        }
    }

    private fun stopWriter() {
        val thread = writer ?: return
        writer = null
        thread.interrupt()
        try {
            thread.join(500)
        } catch (_: InterruptedException) {
            Thread.currentThread().interrupt()
        }
    }

    private fun startPing() {
        stopPing()

        pingThread = Thread({
            while (running && !paused && connected) {
                val now = SystemClock.elapsedRealtime()
                lastPingTimestamp = now.toInt()
                lastPingSentAt = now
                enqueue(Protocol.Frame(Protocol.TYPE_PING, Protocol.encodePing(now.toInt())))

                try {
                    Thread.sleep(1000)
                } catch (_: InterruptedException) {
                    break
                }
            }
        }, "surface-ping").apply {
            isDaemon = true
            start()
        }
    }

    private fun stopPing() {
        val thread = pingThread ?: return
        pingThread = null
        thread.interrupt()
    }

    private fun closeConnection() {
        connected = false
        closeSocket()
        stopPing()
        stopWriter()
        outbound.clear()
    }

    private fun closeSocket() {
        val current = socket
        socket = null
        try {
            current?.close()
        } catch (_: IOException) {
        }
    }

    private fun isLoopback(host: String): Boolean =
        host == "127.0.0.1" ||
            host == "::1" ||
            host.equals("localhost", ignoreCase = true)

    companion object {
        private const val TAG = "SurfaceClient"
        private const val CONNECT_TIMEOUT_MS = 2000
        private const val HANDSHAKE_TIMEOUT_MS = 2500
    }
}

/** Stable per-install device identity. The PC keys screen assignment on this. */
object DeviceIdentity {
    fun get(context: Context): String {
        val prefs = context.getSharedPreferences("surface", Context.MODE_PRIVATE)
        prefs.getString("deviceId", null)?.let { return it }

        val androidId = Settings.Secure.getString(
            context.contentResolver,
            Settings.Secure.ANDROID_ID,
        )

        val id = if (!androidId.isNullOrBlank()) {
            val digest = MessageDigest.getInstance("SHA-256")
                .digest(androidId.toByteArray(Charsets.UTF_8))
            buildString {
                for (byte in digest.take(8)) {
                    append("%02x".format(byte.toInt() and 0xFF))
                }
            }
        } else {
            UUID.randomUUID().toString().replace("-", "").take(16)
        }

        prefs.edit().putString("deviceId", id).apply()
        return id
    }
}

data class DiscoveredPc(val ip: String, val port: Int, val name: String)

/** UDP broadcast discovery. Manual IP remains the fallback when a router blocks broadcast. */
object Discovery {
    fun discover(timeoutMs: Int): DiscoveredPc? {
        try {
            DatagramSocket().use { socket ->
                socket.broadcast = true
                socket.soTimeout = 250

                val message = Protocol.DISCOVERY_MESSAGE.toByteArray(Charsets.UTF_8)
                val broadcast = InetAddress.getByName("255.255.255.255")

                repeat(3) {
                    socket.send(
                        DatagramPacket(message, message.size, broadcast, Protocol.DISCOVERY_PORT),
                    )
                    try {
                        Thread.sleep(100)
                    } catch (_: InterruptedException) {
                        return null
                    }
                }

                val deadline = SystemClock.elapsedRealtime() + timeoutMs
                val buffer = ByteArray(2048)

                while (SystemClock.elapsedRealtime() < deadline) {
                    val packet = DatagramPacket(buffer, buffer.size)
                    try {
                        socket.receive(packet)
                    } catch (_: SocketTimeoutException) {
                        continue
                    }

                    try {
                        val json = JSONObject(
                            String(packet.data, 0, packet.length, Charsets.UTF_8),
                        )
                        val ip = json.optString("ip")
                        if (ip.isNotBlank()) {
                            return DiscoveredPc(
                                ip = ip,
                                port = json.optInt("port", Protocol.DEFAULT_PORT),
                                name = json.optString("name", "PC"),
                            )
                        }
                    } catch (_: Exception) {
                        // Ignore malformed replies.
                    }
                }
            }
        } catch (e: Exception) {
            Log.w("SurfaceDiscovery", "Discovery failed", e)
        }

        return null
    }
}
