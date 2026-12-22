package com.sanekxarcs.fixerrors.core

object TextOps {
    private val UA_TO_EN: Map<Char, Char> = mapOf(
        'й' to 'q', 'ц' to 'w', 'у' to 'e', 'к' to 'r', 'е' to 't', 'н' to 'y', 'г' to 'u', 'ш' to 'i', 'щ' to 'o', 'з' to 'p', 'х' to '[', 'ї' to ']',
        'ф' to 'a', 'і' to 's', 'в' to 'd', 'а' to 'f', 'п' to 'g', 'р' to 'h', 'о' to 'j', 'л' to 'k', 'д' to 'l', 'ж' to ';', 'є' to '\'',
        'я' to 'z', 'ч' to 'x', 'с' to 'c', 'м' to 'v', 'и' to 'b', 'т' to 'n', 'ь' to 'm', 'б' to ',', 'ю' to '.',
        'Й' to 'Q', 'Ц' to 'W', 'У' to 'E', 'К' to 'R', 'Е' to 'T', 'Н' to 'Y', 'Г' to 'U', 'Ш' to 'I', 'Щ' to 'O', 'З' to 'P', 'Х' to '{', 'Ї' to '}',
        'Ф' to 'A', 'І' to 'S', 'В' to 'D', 'А' to 'F', 'П' to 'G', 'Р' to 'H', 'О' to 'J', 'Л' to 'K', 'Д' to 'L', 'Ж' to ':', 'Є' to '"',
        'Я' to 'Z', 'Ч' to 'X', 'С' to 'C', 'М' to 'V', 'И' to 'B', 'Т' to 'N', 'Ь' to 'M', 'Б' to '<', 'Ю' to '>',
    )

    private val EN_TO_UA: Map<Char, Char> = mapOf(
        'q' to 'й', 'w' to 'ц', 'e' to 'у', 'r' to 'к', 't' to 'е', 'y' to 'н', 'u' to 'г', 'i' to 'ш', 'o' to 'щ', 'p' to 'з',
        'a' to 'ф', 's' to 'і', 'd' to 'в', 'f' to 'а', 'g' to 'п', 'h' to 'р', 'j' to 'о', 'k' to 'л', 'l' to 'д',
        'z' to 'я', 'x' to 'ч', 'c' to 'с', 'v' to 'м', 'b' to 'и', 'n' to 'т', 'm' to 'ь',
        'Q' to 'Й', 'W' to 'Ц', 'E' to 'У', 'R' to 'К', 'T' to 'Е', 'Y' to 'Н', 'U' to 'Г', 'I' to 'Ш', 'O' to 'Щ', 'P' to 'З',
        'A' to 'Ф', 'S' to 'І', 'D' to 'В', 'F' to 'А', 'G' to 'П', 'H' to 'Р', 'J' to 'О', 'K' to 'Л', 'L' to 'Д',
        'Z' to 'Я', 'X' to 'Ч', 'C' to 'С', 'V' to 'М', 'B' to 'И', 'N' to 'Т', 'M' to 'Ь',
    )

    private fun isCyrillic(ch: Char) = ch in 'а'..'я' || ch in 'А'..'Я' || ch in "іІїЇєЄ"
    private fun isLatin(ch: Char) = ch in 'a'..'z' || ch in 'A'..'Z'

    /** Swaps text typed in the wrong keyboard layout (Ukrainian ↔ English). Runs locally. */
    fun translitKeyboard(text: String): String {
        val cyrillic = text.count(::isCyrillic)
        val latin = text.count(::isLatin)
        if (cyrillic == 0 && latin == 0) return text
        val map = if (cyrillic >= latin) UA_TO_EN else EN_TO_UA
        return buildString(text.length) { for (ch in text) append(map[ch] ?: ch) }
    }

    // Models trim their answers, but a selected word can arrive as "word " and a
    // line selection can end with a newline. Keep the selection's own edge
    // whitespace so the replacement does not glue words or lines together.
    fun matchEdgeWhitespace(original: String, fixed: String): String {
        val leading = original.takeWhile { it.isWhitespace() }
        val trailing = if (leading.length == original.length) "" else original.takeLastWhile { it.isWhitespace() }
        return leading + fixed.trim() + trailing
    }

    /**
     * Puts dictated text into a field in place of `start..end` (the cursor when both
     * are equal), with a space where it would otherwise touch a neighbouring word.
     * Returns the piece that was inserted and the new field text.
     */
    fun insertAt(current: String, start: Int, end: Int, spoken: String): Pair<String, String> {
        val before = current.substring(0, start)
        val after = current.substring(end)
        val text = spoken.trim()
        val lead = if (before.isNotEmpty() && !before.last().isWhitespace() && text.firstOrNull()?.isLetterOrDigit() == true) " " else ""
        val tail = if (after.firstOrNull()?.isLetterOrDigit() == true) " " else ""
        val piece = lead + text + tail
        return piece to (before + piece + after)
    }

    /**
     * Models sometimes repeat the quotes the text is wrapped in inside the prompt.
     * Quotes that belong to the text stay: when the user's own text was quoted, or
     * when there are more of them inside, as in `"Yes" or "No"`.
     */
    fun stripSurroundingQuotes(text: String, original: String = ""): String {
        val quote = text.firstOrNull()?.takeIf { it == '"' || it == '\'' } ?: return text
        if (text.length < 2 || text.last() != quote) return text
        val inner = text.substring(1, text.length - 1)
        val own = original.trim()
        if (own.length > 1 && own.first() == quote && own.last() == quote) return text
        return if (quote in inner) text else inner
    }

    enum class Written { YES, NO, PARTLY }

    /** Whether a field that held `before` and was asked to hold `wanted` took it, judging by what it holds `now`. */
    fun checkWritten(before: String, wanted: String, now: String): Written {
        fun plain(text: String) = text.replace("\r\n", "\n").replace('\u00A0', ' ').trim()
        val held = plain(now)
        val target = plain(wanted)
        return when {
            held == target -> Written.YES
            held == plain(before) || held.isEmpty() -> Written.NO
            // A field with a length limit keeps only the beginning.
            target.startsWith(held) -> Written.PARTLY
            // Changed to something else: the app formats what it is given.
            else -> Written.YES
        }
    }

    fun isCapacityError(message: String?): Boolean {
        if (message.isNullOrEmpty()) return false
        val m = message.lowercase()
        return m.contains("high demand") || m.contains("overload") || m.contains("resource_exhausted") ||
            m.contains("service unavailable") || m.contains("temporarily unavailable") || m.contains("capacity")
    }

    fun formatNumber(value: Long): String = String.format(java.util.Locale.US, "%,d", value)
}
