package com.poormanspedal.surface

import android.app.Activity
import android.content.SharedPreferences
import android.content.res.Configuration
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.os.Bundle
import android.text.InputType
import android.util.Log
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.WindowManager
import android.view.inputmethod.EditorInfo
import android.widget.Button
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import org.json.JSONObject

/**
 * Single Activity shell. The PC supplies the screen; this app renders it and reports touches.
 */
class MainActivity : Activity() {

    private lateinit var prefs: SharedPreferences
    private lateinit var surfaceView: SurfaceCanvasView
    private lateinit var statusText: TextView
    private lateinit var rttText: TextView
    private lateinit var setupPanel: LinearLayout
    private lateinit var hostInput: EditText
    private lateinit var codeInput: EditText
    private lateinit var errorText: TextView
    private lateinit var findButton: Button

    private var client: SurfaceClient? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)

        prefs = getSharedPreferences(PREFS, MODE_PRIVATE)
        buildUi()
        surfaceView.vibrateWhilePressed = prefs.getBoolean(KEY_VIBRATION, false)
        applyImmersive()
        loadCachedScreen()

        val savedHost = prefs.getString(KEY_HOST, "").orEmpty()
        val savedCode = prefs.getString(KEY_CODE, "").orEmpty()
        hostInput.setText(savedHost)
        codeInput.setText(savedCode)

        val surfaceClient = SurfaceClient(this, listener)
        client = surfaceClient
        surfaceView.onTouchSamples = { samples -> surfaceClient.sendTouch(samples) }
        surfaceView.onSurfaceResized = { width, height, densityDpi ->
            surfaceClient.sendResize(width, height, densityDpi)
        }

        // USB first, then discovery, then the saved Wi-Fi host.
        surfaceClient.startAuto(savedHost, Protocol.DEFAULT_PORT, savedCode)

        if (!surfaceView.hasScreen) {
            setupPanel.visibility = View.VISIBLE
        }
    }

    private fun buildUi() {
        val root = FrameLayout(this).apply { setBackgroundColor(Color.BLACK) }

        surfaceView = SurfaceCanvasView(this)
        root.addView(
            surfaceView,
            FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.MATCH_PARENT,
                FrameLayout.LayoutParams.MATCH_PARENT,
            ),
        )

        val statusBar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setPadding(dp(10), dp(4), dp(6), dp(4))
            setBackgroundColor(0x99000000.toInt())
        }

        statusText = TextView(this).apply {
            setTextColor(Color.WHITE)
            textSize = 12f
            text = "Starting…"
            maxLines = 1
        }

        rttText = TextView(this).apply {
            setTextColor(0xFF8FC4BB.toInt())
            textSize = 12f
            setPadding(dp(12), 0, 0, 0)
        }

        val setupButton = TextView(this).apply {
            text = "SETUP"
            setTextColor(0xFFDAB982.toInt())
            textSize = 11f
            setPadding(dp(12), dp(6), dp(4), dp(6))
            setOnClickListener { toggleSetup() }
        }

        statusBar.addView(
            statusText,
            LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f),
        )
        statusBar.addView(
            rttText,
            LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT,
                LinearLayout.LayoutParams.WRAP_CONTENT,
            ),
        )
        statusBar.addView(
            setupButton,
            LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT,
                LinearLayout.LayoutParams.WRAP_CONTENT,
            ),
        )

        root.addView(
            statusBar,
            FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.MATCH_PARENT,
                FrameLayout.LayoutParams.WRAP_CONTENT,
                Gravity.TOP,
            ),
        )

        setupPanel = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(18), dp(16), dp(18), dp(16))
            background = GradientDrawable().apply {
                setColor(0xF0050505.toInt())
                setStroke(dp(3), 0xFFB88D53.toInt())
            }
        }

        setupPanel.addView(
            TextView(this).apply {
                text = "Connect to PC"
                setTextColor(Color.WHITE)
                textSize = 18f
                setTypeface(typeface, Typeface.BOLD)
            },
        )

        errorText = TextView(this).apply {
            setTextColor(0xFFFF6B6B.toInt())
            textSize = 11f
            setPadding(0, dp(6), 0, 0)
            visibility = View.GONE
        }
        setupPanel.addView(errorText)

        hostInput = EditText(this).apply {
            hint = "192.168.1.10"
            inputType = InputType.TYPE_CLASS_TEXT
            setTextColor(Color.WHITE)
            setHintTextColor(0xFF777780.toInt())
            textSize = 14f
            isSingleLine = true
        }
        addField("PC IP address", hostInput)

        codeInput = EditText(this).apply {
            hint = "access code"
            inputType = InputType.TYPE_CLASS_NUMBER
            setTextColor(Color.WHITE)
            setHintTextColor(0xFF777780.toInt())
            textSize = 14f
            isSingleLine = true
            imeOptions = EditorInfo.IME_ACTION_DONE
            setOnEditorActionListener { _, actionId, _ ->
                if (actionId == EditorInfo.IME_ACTION_DONE) {
                    connectFromInputs()
                    true
                } else {
                    false
                }
            }
        }
        addField("Access code", codeInput)

        val buttonRow = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            setPadding(0, dp(14), 0, 0)
        }

        val connectButton = Button(this).apply {
            text = "Connect"
            isAllCaps = false
            setOnClickListener { connectFromInputs() }
        }

        findButton = Button(this).apply {
            text = "Find PC"
            isAllCaps = false
            setOnClickListener { findPc() }
        }

        val usbButton = Button(this).apply {
            text = "USB"
            isAllCaps = false
            setOnClickListener {
                hostInput.setText("127.0.0.1")
                connectFromInputs()
            }
        }

        buttonRow.addView(connectButton, LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f))
        buttonRow.addView(findButton, LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f))
        buttonRow.addView(usbButton, LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f))
        setupPanel.addView(buttonRow)

        val scroll = ScrollView(this).apply {
            addView(
                setupPanel,
                FrameLayout.LayoutParams(
                    FrameLayout.LayoutParams.MATCH_PARENT,
                    FrameLayout.LayoutParams.WRAP_CONTENT,
                ),
            )
        }

        root.addView(
            scroll,
            FrameLayout.LayoutParams(dp(340), FrameLayout.LayoutParams.WRAP_CONTENT, Gravity.CENTER),
        )

        setContentView(root)
    }

    private fun addField(label: String, field: EditText) {
        setupPanel.addView(
            TextView(this).apply {
                text = label
                setTextColor(0xFFB0B0BB.toInt())
                textSize = 11f
                setPadding(0, dp(10), 0, dp(2))
            },
        )
        setupPanel.addView(
            field,
            LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT,
            ),
        )
    }

    private fun loadCachedScreen() {
        val cached = prefs.getString(KEY_SCREEN, null) ?: return
        try {
            surfaceView.setScreen(ScreenParser.parseDefinition(JSONObject(cached)))
        } catch (_: Exception) {
            prefs.edit().remove(KEY_SCREEN).apply()
        }
    }

    private fun connectFromInputs() {
        val host = hostInput.text.toString().trim()
        val code = codeInput.text.toString().trim()

        if (host.isBlank()) {
            showError("Enter the PC's IP address.")
            return
        }

        val editor = prefs.edit().putString(KEY_CODE, code)
        if (host == "127.0.0.1" || host.equals("localhost", ignoreCase = true)) {
            // Do not pin USB as the only path; next launch probes USB then discovery.
            editor.remove(KEY_HOST)
        } else {
            editor.putString(KEY_HOST, host)
        }
        editor.apply()

        errorText.visibility = View.GONE
        setupPanel.visibility = View.GONE
        statusText.text = "Connecting to $host…"
        client?.connect(host, Protocol.DEFAULT_PORT, code)
    }

    private fun findPc() {
        errorText.visibility = View.GONE
        findButton.isEnabled = false
        statusText.text = "Searching for PC…"

        Thread({
            val found = Discovery.discover(2500)
            runOnUiThread {
                findButton.isEnabled = true
                if (found == null) {
                    showError("No PC answered. Check Wi-Fi or enter the IP manually.")
                    return@runOnUiThread
                }

                hostInput.setText(found.ip)
                statusText.text = "Found ${found.name} at ${found.ip}"
                connectFromInputs()
            }
        }, "surface-discovery-ui").start()
    }

    private fun toggleSetup() {
        setupPanel.visibility =
            if (setupPanel.visibility == View.VISIBLE) View.GONE else View.VISIBLE
    }

    private fun showError(message: String) {
        errorText.text = message
        errorText.visibility = View.VISIBLE
        setupPanel.visibility = View.VISIBLE
    }

    private fun applyImmersive() {
        @Suppress("DEPRECATION")
        window.decorView.systemUiVisibility =
            View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY or
            View.SYSTEM_UI_FLAG_FULLSCREEN or
            View.SYSTEM_UI_FLAG_HIDE_NAVIGATION or
            View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN or
            View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION or
            View.SYSTEM_UI_FLAG_LAYOUT_STABLE
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (hasFocus) applyImmersive()
    }

    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        applyImmersive()
        // The view's onSizeChanged sends Resize; the current screen re-renders automatically.
    }

    override fun onDestroy() {
        client?.stop()
        client = null
        super.onDestroy()
    }

    private fun dp(value: Int): Int =
        TypedValue.applyDimension(
            TypedValue.COMPLEX_UNIT_DIP,
            value.toFloat(),
            resources.displayMetrics,
        ).toInt()

    private val listener = object : SurfaceClient.Listener {
        override fun onState(state: SurfaceClient.State, detail: String) {
            Log.i(TAG, "state=$state $detail")
            runOnUiThread {
                statusText.text = when (state) {
                    SurfaceClient.State.IDLE -> "Idle"
                    SurfaceClient.State.PROBING_USB -> "Checking USB…"
                    SurfaceClient.State.DISCOVERING -> "Searching Wi-Fi…"
                    SurfaceClient.State.CONNECTING -> "Connecting… $detail"
                    SurfaceClient.State.HANDSHAKING -> "Handshaking…"
                    SurfaceClient.State.READY -> "Connected · $detail"
                    SurfaceClient.State.RECONNECTING -> "Reconnecting… $detail"
                    SurfaceClient.State.WAITING -> detail
                    SurfaceClient.State.STOPPED -> "Stopped"
                }

                if (state == SurfaceClient.State.READY) {
                    setupPanel.visibility = View.GONE
                    errorText.visibility = View.GONE
                } else if (state == SurfaceClient.State.WAITING && !surfaceView.hasScreen) {
                    setupPanel.visibility = View.VISIBLE
                }
            }
        }

        override fun onWelcome(serverName: String, heartbeatMs: Int) {
            runOnUiThread { statusText.text = "Connected to $serverName" }
        }

        override fun onVibrationSetting(enabled: Boolean) {
            runOnUiThread {
                surfaceView.vibrateWhilePressed = enabled
                prefs.edit().putBoolean(KEY_VIBRATION, enabled).apply()
            }
        }

        override fun onScreen(screen: ScreenDefinition, definitionJson: String) {
            Log.i(TAG, "screen=${screen.id} rev=${screen.rev} regions=${screen.regions.size}")
            runOnUiThread {
                surfaceView.setScreen(screen)
                prefs.edit().putString(KEY_SCREEN, definitionJson).apply()
                setupPanel.visibility = View.GONE
            }
        }

        override fun onScreenCleared() {
            runOnUiThread {
                surfaceView.setScreen(null)
                prefs.edit().remove(KEY_SCREEN).apply()
            }
        }

        override fun onRtt(rttMs: Long) {
            Log.d(TAG, "rtt=${rttMs}ms")
            runOnUiThread {
                rttText.text = "RTT $rttMs ms"
                rttText.setTextColor(
                    when {
                        rttMs <= 10 -> 0xFF7BE08A.toInt()
                        rttMs <= 30 -> 0xFFE0C23B.toInt()
                        else -> 0xFFFF6B6B.toInt()
                    },
                )
            }
        }

        override fun onError(code: String, message: String) {
            Log.w(TAG, "error=$code $message")
            runOnUiThread {
                showError("$message ($code)")
                if (code == "bad_access_code") {
                    codeInput.requestFocus()
                }
            }
        }
    }

    companion object {
        private const val TAG = "PoorMansPedalSurface"
        private const val PREFS = "surface"
        private const val KEY_HOST = "host"
        private const val KEY_CODE = "accessCode"
        private const val KEY_SCREEN = "screen"
        private const val KEY_VIBRATION = "vibrateWhilePressed"
    }
}
