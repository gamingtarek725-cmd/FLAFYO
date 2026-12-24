package com.flafyo.gametranslator.translation

import org.junit.Assert.assertEquals
import org.junit.Test

class GameGlossaryStoreTest {
    @Test
    fun normalizeTrimsAndCollapsesWhitespace() {
        assertEquals("press start", GameGlossaryStore.normalize("  Press   Start  "))
    }

    @Test
    fun normalizeUsesLocaleIndependentLowercase() {
        assertEquals("continue", GameGlossaryStore.normalize("CONTINUE"))
    }

    @Test
    fun normalizePreservesArabicText() {
        assertEquals("ابدأ اللعبة", GameGlossaryStore.normalize("  ابدأ   اللعبة "))
    }

    @Test
    fun normalizeReturnsEmptyForWhitespaceOnlyInput() {
        assertEquals("", GameGlossaryStore.normalize(" \n\t "))
    }
}
