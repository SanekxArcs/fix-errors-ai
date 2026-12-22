package com.sanekxarcs.fixerrors.data

import com.sanekxarcs.fixerrors.core.TextOps.formatNumber
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import kotlin.math.ceil
import kotlin.math.max

class ModelLimitException(message: String) : Exception(message)

class ModelCaps(val inputTokenLimit: Long, val outputTokenLimit: Long)

/**
 * Personal per-model budgets (requests and tokens per minute and per day).
 * A port of `extension for browsers/public/model-limits.js`.
 */
object ModelLimits {
    private val lock = Mutex()
    private val PACIFIC = ZoneId.of("America/Los_Angeles")
    private val DAY_FORMAT = DateTimeFormatter.ofPattern("yyyy-MM-dd")

    private val UNLIMITED = LimitProfile(
        rpm = Long.MAX_VALUE, tpm = Long.MAX_VALUE, rpd = Long.MAX_VALUE, tpd = 0,
        maxInputTokens = Long.MAX_VALUE, maxOutputTokens = Long.MAX_VALUE, enabled = false,
    )

    fun key(provider: String, model: String, endpoint: String = ""): String =
        if (provider == "lmstudio") "lmstudio:${endpoint.trimEnd('/')}:${model.ifEmpty { "server-default" }}"
        else "gemini:$model"

    /** Daily budgets reset at midnight Pacific time, like Google's quotas. */
    fun quotaDay(at: Long = System.currentTimeMillis()): String =
        DAY_FORMAT.format(Instant.ofEpochMilli(at).atZone(PACIFIC))

    fun budgetsEnabled(): Boolean = Store.modelLimitsEnabled ?: Store.modelLimits.isNotEmpty()

    fun profile(key: String): LimitProfile {
        if (!budgetsEnabled()) return UNLIMITED
        val limits = Store.modelLimits[key]
        if (limits == null || listOf(limits.rpm, limits.tpm, limits.rpd, limits.maxInputTokens, limits.maxOutputTokens).any { it <= 0 }) {
            throw ModelLimitException("Set this model's limits in Settings → Model limits before processing text.")
        }
        if (limits.tpd < 0) throw ModelLimitException("The model's daily token limit is invalid. Check Settings → Model limits.")
        return limits
    }

    /** The usage record with expired entries dropped and the day rolled over. */
    fun currentUsage(record: ModelUsage?, now: Long = System.currentTimeMillis()): ModelUsage {
        val day = quotaDay(now)
        val sameDay = record?.day == day
        return ModelUsage(
            day = day,
            requestsDay = if (sameDay) record.requestsDay else 0,
            tokensDay = if (sameDay) record.tokensDay else 0,
            entries = record?.entries.orEmpty().filter { it.at > now - 60_000 }.toMutableList(),
            cooldownUntil = record?.cooldownUntil ?: 0,
        )
    }

    private fun checkBudget(limits: LimitProfile, usage: ModelUsage, inputTokens: Long = 0, now: Long = System.currentTimeMillis()) {
        if (usage.cooldownUntil > now) {
            throw ModelLimitException("This model is cooling down. Try again in ${ceil((usage.cooldownUntil - now) / 1000.0).toLong()} seconds.")
        }
        if (usage.requestsDay >= limits.rpd) throw ModelLimitException("Daily request limit reached for this model. It resets at midnight Pacific time.")
        if (limits.tpd > 0 && usage.tokensDay + inputTokens > limits.tpd) {
            throw ModelLimitException("Daily input-token limit reached for this model. It resets at midnight Pacific time.")
        }
        if (usage.entries.size >= limits.rpm) {
            val wait = max(1L, ceil((usage.entries[0].at + 60_000 - now) / 1000.0).toLong())
            throw ModelLimitException("Requests-per-minute limit reached for this model. Try again in $wait seconds.")
        }
        if (inputTokens > limits.maxInputTokens) {
            throw ModelLimitException(
                "This text needs ${formatNumber(inputTokens)} input tokens; this model's configured input limit is " +
                    "${formatNumber(limits.maxInputTokens)}. Shorten the text or included context."
            )
        }
        if (inputTokens > limits.tpm) {
            throw ModelLimitException("This request alone exceeds the model's input tokens per minute. Shorten the text or included context.")
        }
        if (usage.entries.sumOf { it.tokens } > limits.tpm - inputTokens) {
            throw ModelLimitException("Input-token limit per minute reached for this model. Wait up to 60 seconds or shorten the text.")
        }
    }

    fun checkAvailability(key: String): LimitProfile {
        val limits = profile(key)
        checkBudget(limits, currentUsage(Store.modelUsage[key]))
        return limits
    }

    /**
     * Reserves one request before it is sent. Failed or cancelled attempts keep
     * their reservation, so retries and parallel requests cannot pass the budget.
     */
    suspend fun reserve(key: String, inputTokens: Long, caps: ModelCaps? = null): LimitProfile = lock.withLock {
        if (inputTokens < 0) throw ModelLimitException("Could not determine this request's token count. No text-generation request was sent.")
        val configured = profile(key)
        val limits = if (caps == null) configured else configured.copy(
            maxInputTokens = minOf(configured.maxInputTokens, caps.inputTokenLimit),
            maxOutputTokens = minOf(configured.maxOutputTokens, caps.outputTokenLimit),
        )
        val all = Store.modelUsage.toMutableMap()
        val now = System.currentTimeMillis()
        val usage = currentUsage(all[key], now)
        checkBudget(limits, usage, inputTokens, now)
        usage.entries.add(UsageEntry(now, inputTokens))
        usage.requestsDay += 1
        usage.tokensDay += inputTokens
        all[key] = usage
        Store.modelUsage = all
        limits
    }

    /** After a 429 from the provider: leave the model alone for as long as it asks (60 seconds when it does not say). */
    suspend fun rememberCooldown(key: String, seconds: Double) = lock.withLock {
        val all = Store.modelUsage.toMutableMap()
        val usage = currentUsage(all[key])
        usage.cooldownUntil = max(usage.cooldownUntil, System.currentTimeMillis() + (max(1.0, seconds) * 1000).toLong())
        all[key] = usage
        Store.modelUsage = all
    }
}
