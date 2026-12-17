package dev.aisec.mobile

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight

internal object Brand {
    val Blue = Color(0xFF2F7BFF)
    val Cyan = Color(0xFF22D3EE)
    val Navy = Color(0xFF03081E)
    val Online = Color(0xFF22C55E)
    val Warning = Color(0xFFF59E0B)
    val Danger = Color(0xFFEF4444)
}

private val Dark = darkColorScheme(
    primary = Brand.Blue, onPrimary = Color.White,
    primaryContainer = Color(0xFF0F2A66), onPrimaryContainer = Color(0xFFD6E3FF),
    secondary = Brand.Cyan, onSecondary = Color(0xFF00222A),
    secondaryContainer = Color(0xFF0B3440), onSecondaryContainer = Color(0xFFB6F1FF),
    background = Brand.Navy, onBackground = Color(0xFFE3E8F5),
    surface = Color(0xFF070F2A), onSurface = Color(0xFFE3E8F5),
    surfaceVariant = Color(0xFF111C3D), onSurfaceVariant = Color(0xFFA8B3CF),
    surfaceContainer = Color(0xFF0C1634), surfaceContainerHigh = Color(0xFF121E42),
    surfaceContainerHighest = Color(0xFF18264F), surfaceContainerLow = Color(0xFF09122E),
    outline = Color(0xFF3A4A72), outlineVariant = Color(0xFF223055),
    error = Color(0xFFFF6B6B), onError = Color(0xFF3A0000),
)

private val Light = lightColorScheme(
    primary = Color(0xFF1F5FD6), onPrimary = Color.White,
    primaryContainer = Color(0xFFDCE6FF), onPrimaryContainer = Color(0xFF001A43),
    secondary = Color(0xFF00839A), onSecondary = Color.White,
    secondaryContainer = Color(0xFFCFF4FC), onSecondaryContainer = Color(0xFF001F25),
    background = Color(0xFFF6F8FD), onBackground = Color(0xFF0D1530),
    surface = Color.White, onSurface = Color(0xFF0D1530),
    surfaceVariant = Color(0xFFE6EBF5), onSurfaceVariant = Color(0xFF475272),
    surfaceContainer = Color(0xFFF0F3FA), surfaceContainerHigh = Color(0xFFE9EEF8),
    surfaceContainerHighest = Color(0xFFE2E8F4), surfaceContainerLow = Color(0xFFF4F6FC),
    outline = Color(0xFF7B86A3), outlineVariant = Color(0xFFC9D1E4),
)

private val Type = Typography().let {
    it.copy(
        headlineMedium = it.headlineMedium.copy(fontWeight = FontWeight.Bold),
        titleLarge = it.titleLarge.copy(fontWeight = FontWeight.SemiBold),
        titleMedium = it.titleMedium.copy(fontWeight = FontWeight.SemiBold),
    )
}

@Composable
internal fun AisecTheme(mode: ThemeMode, content: @Composable () -> Unit) {
    val dark = when (mode) {
        ThemeMode.System -> isSystemInDarkTheme()
        ThemeMode.Dark -> true
        ThemeMode.Light -> false
    }
    MaterialTheme(colorScheme = if (dark) Dark else Light, typography = Type, content = content)
}
