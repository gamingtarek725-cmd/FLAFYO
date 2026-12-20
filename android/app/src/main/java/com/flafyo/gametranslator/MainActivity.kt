package com.flafyo.gametranslator

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContent {
            FlafyoAndroidTheme {
                FoundationScreen()
            }
        }
    }
}

@Composable
private fun FlafyoAndroidTheme(content: @Composable () -> Unit) {
    MaterialTheme(
        colorScheme = darkColorScheme(
            primary = Color(0xFF00D9A5),
            secondary = Color(0xFF4DE1FF),
            background = Color(0xFF080B12),
            surface = Color(0xFF111722)
        ),
        content = content
    )
}

@Composable
private fun FoundationScreen() {
    Surface(
        modifier = Modifier.fillMaxSize(),
        color = Color(0xFF080B12)
    ) {
        Column(
            modifier = Modifier
                .fillMaxSize()
                .padding(24.dp),
            horizontalAlignment = Alignment.Start,
            verticalArrangement = Arrangement.Center
        ) {
            Text(
                text = "FLAFYO",
                color = Color(0xFF00D9A5),
                fontSize = 16.sp,
                fontWeight = FontWeight.Bold
            )
            Spacer(Modifier.height(10.dp))
            Text(
                text = "GAME TRANSLATOR",
                color = Color.White,
                fontSize = 28.sp,
                fontWeight = FontWeight.ExtraBold
            )
            Spacer(Modifier.height(16.dp))
            Text(
                text = "Android Edition",
                color = Color(0xFF4DE1FF),
                fontSize = 18.sp
            )
            Spacer(Modifier.height(28.dp))
            Text(
                text = "مشروع Android مستقل قيد التأسيس. لم يتم تفعيل OCR أو التقاط الشاشة أو الترجمة بعد.",
                color = Color(0xFFD7DEE9),
                fontSize = 15.sp,
                lineHeight = 23.sp
            )
            Spacer(Modifier.height(12.dp))
            Text(
                text = "Foundation  •  v0.1.0-dev",
                color = Color(0xFF8793A5),
                fontSize = 12.sp
            )
        }
    }
}
