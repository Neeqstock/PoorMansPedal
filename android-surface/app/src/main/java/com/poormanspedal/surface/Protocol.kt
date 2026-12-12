package com.poormanspedal.surface

import android.graphics.Color
import org.json.JSONArray
import org.json.JSONObject
import java.io.EOFException
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder

/**
 * Wire protocol v1. See AGENTS.md.
 *
 * Frame: [u32 payloadLength little-endian][u8 type][payload]
 * Touch batch: [u16 count] then count * 12-byte samples.
 */
object Protocol {
    const val VERSION = 1
    const val DEFAULT_PORT = 27300
    const val DISCOVERY_PORT = 27301
    const val DISCOVERY_MESSAGE = "PFPDISCOVER1"
    const val MAX_PAYLOAD = 1024 * 1024

    const val TYPE_HELLO = 0x01
    const val TYPE_WELCOME = 0x02
    const val TYPE_SCREEN_SET = 0x03
    const val TYPE_SCREEN_CLEAR = 0x04
    const val TYPE_SCREEN_ACK = 0x05
    const val TYPE_TOUCH = 0x10
    const val TYPE_PING = 0x20
    const val TYPE_PONG = 0x21
    const val TYPE_RESIZE = 0x30
    const val TYPE_CLIENT_SETTINGS = 0x31
    const val TYPE_HAPTIC = 0x40
    const val TYPE_ERROR = 0x7F

    data class Frame(val type: Int, val payload: ByteArray)

    fun readFrame(input: InputStream): Frame? {
        val header = ByteArray(5)
        var headerRead = 0

        while (headerRead < header.size) {
            val read = input.read(header, headerRead, header.size - headerRead)
            if (read < 0) {
                if (headerRead == 0) return null
                throw EOFException("Truncated frame header")
            }
            headerRead += read
        }

        val length = ByteBuffer.wrap(header, 0, 4)
            .order(ByteOrder.LITTLE_ENDIAN)
            .int

        if (length < 0 || length > MAX_PAYLOAD) {
            throw IOException("Invalid frame length: $length")
        }

        val payload = ByteArray(length)
        var payloadRead = 0
        while (payloadRead < length) {
            val read = input.read(payload, payloadRead, length - payloadRead)
            if (read < 0) throw EOFException("Truncated frame payload")
            payloadRead += read
        }

        return Frame(header[4].toInt() and 0xFF, payload)
    }

    fun writeFrame(output: OutputStream, type: Int, payload: ByteArray) {
        val buffer = ByteBuffer.allocate(5 + payload.size).order(ByteOrder.LITTLE_ENDIAN)
        buffer.putInt(payload.size)
        buffer.put(type.toByte())
        buffer.put(payload)
        output.write(buffer.array())
        output.flush()
    }

    fun encodeTouchBatch(samples: List<TouchSample>): ByteArray {
        val payload = ByteBuffer.allocate(2 + samples.size * TouchSample.SIZE)
            .order(ByteOrder.LITTLE_ENDIAN)

        payload.putShort(samples.size.toShort())

        for (sample in samples) {
            payload.put(sample.action.toByte())
            payload.put(sample.pointerId.toByte())
            payload.put(sample.flags.toByte())
            payload.putShort(sample.x.toShort())
            payload.putShort(sample.y.toShort())
            payload.put(sample.pressure.toByte())
            payload.putInt(sample.timestampMs)
        }

        return payload.array()
    }

    fun encodePing(timestampMs: Int): ByteArray =
        ByteBuffer.allocate(4).order(ByteOrder.LITTLE_ENDIAN).putInt(timestampMs).array()

    fun decodePing(payload: ByteArray): Int? =
        if (payload.size == 4) {
            ByteBuffer.wrap(payload).order(ByteOrder.LITTLE_ENDIAN).int
        } else {
            null
        }

    fun json(payload: ByteArray): JSONObject = JSONObject(String(payload, Charsets.UTF_8))

    fun jsonBytes(json: JSONObject): ByteArray = json.toString().toByteArray(Charsets.UTF_8)
}

object TouchAction {
    const val DOWN = 0
    const val MOVE = 1
    const val UP = 2
    const val CANCEL = 3
}

object TouchFlags {
    const val PRESSURE_VALID = 1
    const val HISTORICAL = 2
    const val PREDICTED = 4
}

data class TouchSample(
    val action: Int,
    val pointerId: Int,
    val flags: Int,
    val x: Int,
    val y: Int,
    val pressure: Int,
    val timestampMs: Int,
) {
    companion object {
        const val SIZE = 12
    }
}

/** A rectangle in normalized 0..1 screen coordinates. */
data class NormalizedRect(
    val x: Float,
    val y: Float,
    val width: Float,
    val height: Float,
) {
    fun contains(px: Float, py: Float): Boolean =
        px >= x && px <= x + width && py >= y && py <= y + height
}

data class RegionDefinition(
    val id: String,
    val rect: NormalizedRect,
    val shape: String,
    val radius: Float,
    val color: Int,
    val pressedColor: Int,
    val label: String?,
    val labelColor: Int,
    val labelSize: Float,
)

data class ScreenDefinition(
    val id: String,
    val rev: Int,
    val background: Int,
    val regions: List<RegionDefinition>,
    val backgroundTexture: String? = null,
) {
    /** Last drawn wins, matching the PC hit-test order. */
    fun hitTest(x: Float, y: Float): RegionDefinition? {
        for (index in regions.indices.reversed()) {
            val region = regions[index]
            if (region.rect.contains(x, y)) return region
        }
        return null
    }
}

object ScreenParser {
    fun parseScreenSet(message: JSONObject): ScreenDefinition? {
        val definition = message.optJSONObject("definition") ?: return null
        return parseDefinition(definition)
    }

    fun parseDefinition(json: JSONObject): ScreenDefinition {
        val regionsJson = json.optJSONArray("regions") ?: JSONArray()
        val regions = ArrayList<RegionDefinition>(regionsJson.length())

        for (index in 0 until regionsJson.length()) {
            val regionJson = regionsJson.optJSONObject(index) ?: continue
            val rectJson = regionJson.optJSONArray("rect") ?: continue
            if (rectJson.length() < 4) continue

            regions += RegionDefinition(
                id = regionJson.optString("id"),
                rect = NormalizedRect(
                    rectJson.optDouble(0, 0.0).toFloat(),
                    rectJson.optDouble(1, 0.0).toFloat(),
                    rectJson.optDouble(2, 0.0).toFloat(),
                    rectJson.optDouble(3, 0.0).toFloat(),
                ),
                shape = regionJson.optString("shape", "rect"),
                radius = regionJson.optDouble("radius", 0.0).toFloat(),
                color = parseColor(regionJson.optString("color"), 0xFF2A2A35.toInt()),
                pressedColor = parseColor(regionJson.optString("pressedColor"), 0xFFE05A2B.toInt()),
                label = regionJson.optString("label", "").ifBlank { null },
                labelColor = parseColor(regionJson.optString("labelColor"), Color.WHITE),
                labelSize = regionJson.optDouble("labelSize", 0.12).toFloat(),
            )
        }

        return ScreenDefinition(
            id = json.optString("id"),
            rev = json.optInt("rev", 0),
            background = parseColor(json.optString("background"), 0xFF101014.toInt()),
            regions = regions,
            backgroundTexture = json.optString("backgroundTexture", "").ifBlank { null },
        )
    }

    fun parseColor(value: String, fallback: Int): Int =
        try {
            if (value.isBlank()) fallback else Color.parseColor(value)
        } catch (_: IllegalArgumentException) {
            fallback
        }
}
