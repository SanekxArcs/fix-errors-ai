package com.sanekxarcs.fixerrors.core

// Learning from corrections: a local word-level diff between the text you wrote
// and the fixed text, plus a running dictionary of the corrections it finds.
// Everything here runs on the device; no request is sent anywhere.
// A port of `extension for browsers/public/learning.js`.

enum class DiffType { EQ, DEL, INS }

class DiffOp(val type: DiffType, val token: String)

class CorrectionExample(val before: String, val del: String, val ins: String, val after: String)

class Correction(val kind: String, val from: String, val to: String, val example: CorrectionExample)

class CorrectionResult(val ops: List<DiffOp>, val similarity: Double, val corrections: List<Correction>)

class MistakeItem(
    val kind: String,
    val from: String,
    val to: String,
    var count: Int,
    val first: String,
    var last: String,
    var example: CorrectionExample?,
)

class Mistakes(
    var version: Int = 1,
    var analyzed: Int = 0,
    val totals: MutableMap<String, Int> = linkedMapOf(),
    val items: MutableMap<String, MistakeItem> = linkedMapOf(),
)

object Learning {
    val KIND_LABELS: Map<String, String> = linkedMapOf(
        "spelling" to "Spelling",
        "punctuation" to "Punctuation",
        "capitalization" to "Capitalization",
        "missing" to "Missing word",
        "extra" to "Extra word",
        "wording" to "Grammar & wording",
        "spacing" to "Spacing",
    )

    // Below this share of unchanged words the model rewrote the text rather than
    // corrected it, and the word pairs the diff finds are noise.
    const val MIN_SIMILARITY = 0.5
    private const val MISTAKE_ITEM_LIMIT = 1500
    private const val MISTAKE_TEXT_LIMIT = 60
    private const val MISTAKE_WORD_LIMIT = 4
    private const val EXAMPLE_CONTEXT_CHARS = 24

    // Largest changed region (original tokens x fixed tokens) the diff will align.
    private const val DIFF_CELL_LIMIT = 2_000_000L

    // Words (with inner apostrophes and hyphens), whitespace runs, and single
    // punctuation marks. Joining the tokens gives the text back exactly.
    private val TOKEN_PATTERN =
        Regex("""[\p{L}\p{N}\p{M}]+(?:['’ʼ-][\p{L}\p{N}\p{M}]+)*|[\s\p{Z}]+|[^\s\p{Z}\p{L}\p{N}\p{M}]""")
    private val WORD_CHAR = Regex("""[\p{L}\p{N}]""")
    private val SPACE_CHAR = Regex("""[\s\p{Z}]""")
    private val SPACE_ONLY = Regex("""^[\s\p{Z}]+$""")

    /** Only "Fix spelling & grammar" results describe mistakes; the other actions rewrite on purpose. */
    fun isLearningAction(action: String?): Boolean = action == null || action == Actions.FIX_GRAMMAR

    fun isWordToken(token: String): Boolean = WORD_CHAR.containsMatchIn(token)

    private fun isSpaceToken(token: String): Boolean = SPACE_ONLY.matches(token)

    fun tokenize(text: String): List<String> = TOKEN_PATTERN.findAll(text).map { it.value }.toList()

    /** Token-level diff. Returns null when the changed region is too large to align. */
    fun diffTexts(original: String, fixed: String): List<DiffOp>? {
        val a = tokenize(original)
        val b = tokenize(fixed)
        var start = 0
        while (start < a.size && start < b.size && a[start] == b[start]) start++
        var endA = a.size
        var endB = b.size
        while (endA > start && endB > start && a[endA - 1] == b[endB - 1]) { endA--; endB-- }
        val n = endA - start
        val m = endB - start
        if (n.toLong() * m.toLong() > DIFF_CELL_LIMIT) return null

        // Longest common subsequence over the changed middle.
        val width = m + 1
        val table = IntArray((n + 1) * width)
        for (i in 1..n) {
            for (j in 1..m) {
                table[i * width + j] = if (a[start + i - 1] == b[start + j - 1]) {
                    table[(i - 1) * width + j - 1] + 1
                } else {
                    maxOf(table[(i - 1) * width + j], table[i * width + j - 1])
                }
            }
        }
        val middle = ArrayList<DiffOp>(n + m)
        var i = n
        var j = m
        while (i > 0 || j > 0) {
            if (i > 0 && j > 0 && a[start + i - 1] == b[start + j - 1]) {
                middle.add(DiffOp(DiffType.EQ, a[start + i - 1])); i--; j--
            } else if (j > 0 && (i == 0 || table[i * width + j - 1] >= table[(i - 1) * width + j])) {
                middle.add(DiffOp(DiffType.INS, b[start + j - 1])); j--
            } else {
                middle.add(DiffOp(DiffType.DEL, a[start + i - 1])); i--
            }
        }
        middle.reverse()

        val ops = ArrayList<DiffOp>(a.size + m)
        for (k in 0 until start) ops.add(DiffOp(DiffType.EQ, a[k]))
        ops.addAll(middle)
        for (k in endA until a.size) ops.add(DiffOp(DiffType.EQ, a[k]))
        return ops
    }

    // Share of the words that survived the fix (0..1). A corrected typo or capital
    // letter still counts as the same word, so a text full of typos stays "similar"
    // while a rewrite does not. Punctuation is ignored.
    private fun diffSimilarity(ops: List<DiffOp>, corrections: List<Correction>): Double {
        var kept = 0
        var originalWords = 0
        var fixedWords = 0
        for (op in ops) {
            if (!isWordToken(op.token)) continue
            if (op.type != DiffType.INS) originalWords++
            if (op.type != DiffType.DEL) fixedWords++
            if (op.type == DiffType.EQ) kept++
        }
        kept += corrections.count { it.kind == "spelling" || it.kind == "capitalization" }
        val words = maxOf(originalWords, fixedWords)
        return if (words > 0) minOf(1.0, kept.toDouble() / words) else 1.0
    }

    // Edit distance where swapping two neighbouring letters counts as one edit.
    private fun editDistance(a: String, b: String): Int {
        val rows = a.length + 1
        val cols = b.length + 1
        val d = Array(rows) { r -> IntArray(cols).also { it[0] = r } }
        for (c in 0 until cols) d[0][c] = c
        for (r in 1 until rows) {
            for (c in 1 until cols) {
                val cost = if (a[r - 1] == b[c - 1]) 0 else 1
                d[r][c] = minOf(d[r - 1][c] + 1, d[r][c - 1] + 1, d[r - 1][c - 1] + cost)
                if (r > 1 && c > 1 && a[r - 1] == b[c - 2] && a[r - 2] == b[c - 1]) {
                    d[r][c] = minOf(d[r][c], d[r - 2][c - 2] + 1)
                }
            }
        }
        return d[rows - 1][cols - 1]
    }

    private fun classifyWordChange(from: String, to: String): String {
        if (from.isEmpty()) return "missing"
        if (to.isEmpty()) return "extra"
        val lowerFrom = from.lowercase()
        val lowerTo = to.lowercase()
        if (lowerFrom == lowerTo) return "capitalization"
        if (SPACE_CHAR.containsMatchIn(from) || SPACE_CHAR.containsMatchIn(to)) return "wording"
        // Very short words differ by one letter all the time ("in"/"on", "a"/"an"),
        // and a pure ending change ("walk"/"walked") is grammar, not a typo.
        if (minOf(lowerFrom.length, lowerTo.length) < 3) return "wording"
        if (lowerTo.startsWith(lowerFrom) || lowerFrom.startsWith(lowerTo)) return "wording"
        val longest = maxOf(lowerFrom.length, lowerTo.length)
        return if (editDistance(lowerFrom, lowerTo) <= maxOf(1, longest / 3)) "spelling" else "wording"
    }

    /** Compares the two texts and lists what changed. Null when they are too large to compare. */
    fun extractCorrections(original: String, fixed: String): CorrectionResult? {
        val ops = diffTexts(original, fixed) ?: return null
        val corrections = ArrayList<Correction>()
        var position = 0 // offset in the original text
        var runStart = -1
        val del = ArrayList<String>()
        val ins = ArrayList<String>()

        fun flush() {
            if (runStart < 0) return
            val start = runStart
            runStart = -1
            val example = CorrectionExample(
                before = original.substring(maxOf(0, start - EXAMPLE_CONTEXT_CHARS), start),
                del = del.joinToString(""),
                ins = ins.joinToString(""),
                after = original.substring(position, minOf(original.length, position + EXAMPLE_CONTEXT_CHARS)),
            )
            val fromWords = del.filter(::isWordToken).joinToString(" ")
            val toWords = ins.filter(::isWordToken).joinToString(" ")
            val fromMarks = del.filter { !isWordToken(it) && !isSpaceToken(it) }.joinToString("")
            val toMarks = ins.filter { !isWordToken(it) && !isSpaceToken(it) }.joinToString("")
            del.clear()
            ins.clear()
            var found = false
            if (fromWords != toWords) {
                val kind = classifyWordChange(fromWords, toWords)
                val keepCase = kind == "capitalization"
                corrections.add(
                    Correction(
                        kind,
                        if (keepCase) fromWords else fromWords.lowercase(),
                        if (keepCase) toWords else toWords.lowercase(),
                        example,
                    )
                )
                found = true
            }
            if (fromMarks != toMarks) {
                corrections.add(Correction("punctuation", fromMarks, toMarks, example))
                found = true
            }
            if (!found) corrections.add(Correction("spacing", "", "", example))
        }

        for (op in ops) {
            if (op.type == DiffType.EQ) {
                flush()
                position += op.token.length
                continue
            }
            if (runStart < 0) runStart = position
            if (op.type == DiffType.DEL) {
                del.add(op.token)
                position += op.token.length
            } else {
                ins.add(op.token)
            }
        }
        flush()
        return CorrectionResult(ops, diffSimilarity(ops, corrections), corrections)
    }

    /** Short plain-text form: `teh → the`, `add ","`, `remove "the"`. */
    fun correctionText(kind: String, from: String, to: String): String {
        if (kind == "spacing") return "spacing"
        if (from.isEmpty()) return "add \"$to\""
        if (to.isEmpty()) return "remove \"$from\""
        return if (kind == "punctuation") "\"$from\" → \"$to\"" else "$from → $to"
    }

    /** Message after a grammar fix: says what was wrong, so the fix teaches. */
    fun fixSummaryMessage(original: String, fixed: String): String {
        if (original == fixed) return "Done! Nothing needed fixing."
        val result = extractCorrections(original, fixed)
        if (result == null || result.similarity < MIN_SIMILARITY) return "Done!"
        val list = result.corrections.filter { it.kind != "spacing" }
        if (list.isEmpty()) return "Done!"
        val shown = list.map { correctionText(it.kind, it.from, it.to) }.filter { it.length <= 30 }.take(2)
        val rest = list.size - shown.size
        val head = "Done! ${list.size} ${if (list.size == 1) "fix" else "fixes"}"
        if (shown.isEmpty()) return "$head."
        return "$head: ${shown.joinToString(", ")}${if (rest > 0) ", +$rest more" else ""}"
    }

    private fun isStorable(correction: Correction): Boolean {
        if (correction.kind == "spacing") return false
        return listOf(correction.from, correction.to).all {
            it.length <= MISTAKE_TEXT_LIMIT && it.split(" ").size <= MISTAKE_WORD_LIMIT
        }
    }

    /** Adds one original/fixed pair to the dictionary (mutates and returns it). */
    fun addEdit(mistakes: Mistakes, original: String, fixed: String, timestamp: String): Mistakes {
        val result = extractCorrections(original, fixed)
        if (result == null || result.similarity < MIN_SIMILARITY) return mistakes
        mistakes.analyzed += 1
        for (correction in result.corrections) {
            mistakes.totals[correction.kind] = (mistakes.totals[correction.kind] ?: 0) + 1
            if (!isStorable(correction)) continue
            val key = "${correction.kind}|${correction.from}|${correction.to}"
            val item = mistakes.items.getOrPut(key) {
                MistakeItem(correction.kind, correction.from, correction.to, 0, timestamp, timestamp, null)
            }
            item.count += 1
            item.last = timestamp
            item.example = correction.example
        }
        if (mistakes.items.size > MISTAKE_ITEM_LIMIT) {
            // Drop the rarest, then the oldest, leaving some room before the next trim.
            val keys = mistakes.items.keys.sortedWith(
                compareBy<String> { mistakes.items.getValue(it).count }.thenBy { mistakes.items.getValue(it).last }
            )
            val keep = (MISTAKE_ITEM_LIMIT * 0.9).toInt()
            for (key in keys.take(keys.size - keep)) mistakes.items.remove(key)
        }
        return mistakes
    }

    /** Most frequent first, then most recent. `kind` is optional. */
    fun topMistakes(mistakes: Mistakes, limit: Int = 50, kind: String = ""): List<MistakeItem> =
        mistakes.items.values
            .filter { kind.isEmpty() || it.kind == kind }
            .sortedWith(compareByDescending<MistakeItem> { it.count }.thenByDescending { it.last })
            .take(limit)
}
