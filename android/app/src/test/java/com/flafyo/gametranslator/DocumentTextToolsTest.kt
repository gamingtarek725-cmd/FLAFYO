package com.flafyo.gametranslator

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class DocumentTextToolsTest {
    @Test
    fun shortTextStaysInOneChunk() {
        assertEquals(listOf("hello world"), splitForTranslation("  hello world  ", 20))
    }

    @Test
    fun longTextIsSplitWithoutLosingWords() {
        val source = "one two three four five six seven eight nine ten"
        val chunks = splitForTranslation(source, 12)

        assertTrue(chunks.all { it.length <= 12 })
        assertEquals(source, chunks.joinToString(" "))
    }

    @Test
    fun longUnbrokenTokenIsStillBounded() {
        val source = "abcdefghijklmnopqrstuv"
        val chunks = splitForTranslation(source, 8)

        assertTrue(chunks.all { it.length <= 8 })
        assertEquals(source, chunks.joinToString(""))
    }

    @Test
    fun blankTextProducesNoChunks() {
        assertTrue(splitForTranslation("   ").isEmpty())
    }

    @Test(expected = IllegalArgumentException::class)
    fun nonPositiveChunkSizeIsRejected() {
        splitForTranslation("hello", 0)
    }
}
