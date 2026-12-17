package dev.aisec.mobile

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.*
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Icon
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

internal val AccentBrush = Brush.linearGradient(listOf(Brand.Blue, Brand.Cyan))

@Composable
internal fun isDarkScheme() = MaterialTheme.colorScheme.background.luminance() < 0.3f

@Composable
internal fun AuroraBackground(modifier: Modifier = Modifier, content: @Composable BoxScope.() -> Unit) {
    val dark = isDarkScheme()
    val base = MaterialTheme.colorScheme.background
    val drift = rememberInfiniteTransition(label = "aurora")
    val a by drift.animateFloat(0f, 1f, infiniteRepeatable(tween(14_000, easing = FastOutSlowInEasing), RepeatMode.Reverse), label = "a")
    val b by drift.animateFloat(0f, 1f, infiniteRepeatable(tween(19_000, easing = FastOutSlowInEasing), RepeatMode.Reverse), label = "b")
    val strength = if (dark) 0.42f else 0.18f
    val violet = Color(0xFF7C3AED)
    Box(modifier
        .background(base)
        .drawBehind {
            fun blob(color: Color, cx: Float, cy: Float, radius: Float) = drawCircle(
                Brush.radialGradient(listOf(color.copy(alpha = strength), Color.Transparent), Offset(cx, cy), radius),
                radius, Offset(cx, cy))
            val w = size.width
            val h = size.height
            blob(Brand.Blue, w * (0.05f + 0.35f * a), h * (0.08f + 0.12f * b), w * 1.0f)
            blob(Brand.Cyan, w * (0.95f - 0.3f * b), h * (0.75f - 0.15f * a), w * 0.9f)
            blob(violet, w * (0.85f - 0.25f * a), h * (0.12f + 0.2f * b), w * 0.65f)
        }
        .drawWithCache {
            val dot = (if (dark) Color.White else Color(0xFF0D1530)).copy(alpha = 0.06f)
            val step = 22.dp.toPx()
            onDrawBehind {
                var y = step / 2
                while (y < size.height) {
                    var x = step / 2
                    while (x < size.width) { drawCircle(dot, 1.dp.toPx(), Offset(x, y)); x += step }
                    y += step
                }
            }
        }) {
        CompositionLocalProvider(LocalContentColor provides MaterialTheme.colorScheme.onBackground) { content() }
    }
}

@Composable
internal fun GlassCard(
    modifier: Modifier = Modifier, brush: Brush? = null, padding: Dp = 20.dp,
    content: @Composable ColumnScope.() -> Unit,
) {
    val dark = isDarkScheme()
    val fill = if (dark) Color(0xFF0B1433).copy(alpha = 0.72f) else Color.White.copy(alpha = 0.82f)
    val line = if (dark) Color.White.copy(alpha = 0.09f) else Color(0xFF0D1530).copy(alpha = 0.08f)
    val shape = RoundedCornerShape(24.dp)
    Column(modifier
        .clip(shape)
        .then(if (brush != null) Modifier.background(brush) else Modifier.background(fill))
        .border(BorderStroke(1.dp, line), shape)
        .padding(padding)) {
        val text = if (brush != null) Color.White else MaterialTheme.colorScheme.onSurface
        CompositionLocalProvider(LocalContentColor provides text) { content() }
    }
}

@Composable
internal fun GradientButton(
    text: String, onClick: () -> Unit, modifier: Modifier = Modifier,
    icon: ImageVector? = null, enabled: Boolean = true, shimmer: Boolean = false,
) {
    val shape = RoundedCornerShape(18.dp)
    val sweep = if (shimmer) rememberInfiniteTransition(label = "shimmer")
        .animateFloat(-1f, 2f, infiniteRepeatable(tween(2600, delayMillis = 900, easing = LinearEasing)), label = "x") else null
    Box(modifier
        .heightIn(min = 56.dp)
        .graphicsLayer { alpha = if (enabled) 1f else 0.4f }
        .clip(shape)
        .background(AccentBrush)
        .drawBehind {
            val x = sweep?.value ?: return@drawBehind
            drawRect(Brush.linearGradient(
                listOf(Color.Transparent, Color.White.copy(alpha = 0.28f), Color.Transparent),
                Offset(size.width * x - size.width * 0.3f, 0f), Offset(size.width * x, size.height)))
        }
        .clickable(enabled = enabled, role = Role.Button, onClick = onClick)
        .padding(horizontal = 20.dp, vertical = 14.dp),
        contentAlignment = Alignment.Center) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            if (icon != null) Icon(icon, null, tint = Color.White, modifier = Modifier.size(20.dp))
            Text(text, color = Color.White, fontWeight = FontWeight.SemiBold, fontSize = 16.sp)
        }
    }
}

@Composable
internal fun PulseDot(color: Color, pulsing: Boolean = true, size: Dp = 10.dp) {
    val halo = if (pulsing) rememberInfiniteTransition(label = "dot")
        .animateFloat(0f, 1f, infiniteRepeatable(tween(1600, easing = LinearOutSlowInEasing)), label = "halo") else null
    Box(Modifier.size(size * 2.2f).drawBehind {
        val r = this.size.minDimension / 2
        halo?.value?.let { p -> drawCircle(color.copy(alpha = 0.45f * (1 - p)), r * (0.45f + 0.55f * p)) }
        drawCircle(color, r * 0.45f)
    })
}

@Composable
internal fun StatusOrb(color: Color, active: Boolean, modifier: Modifier = Modifier, size: Dp = 120.dp) {
    val tint by animateColorAsState(color, tween(600), label = "orb")
    val radar = if (active) rememberInfiniteTransition(label = "radar") else null
    val progress = radar?.animateFloat(0f, 1f, infiniteRepeatable(tween(3000, easing = LinearEasing)), label = "p")
    val breathing = radar?.animateFloat(1f, 1.06f, infiniteRepeatable(tween(1500, easing = FastOutSlowInEasing), RepeatMode.Reverse), label = "b")
    Box(modifier.size(size), contentAlignment = Alignment.Center) {
        Canvas(Modifier.fillMaxSize()) {
            val max = this.size.minDimension / 2
            if (active) for (i in 0 until 3) {
                val t = ((progress?.value ?: 0f) + i / 3f) % 1f
                drawCircle(tint.copy(alpha = 0.7f * (1 - t)), max * (0.42f + 0.58f * t), style = Stroke(1.5.dp.toPx()))
            }
            drawCircle(Brush.radialGradient(listOf(tint.copy(alpha = 0.55f), Color.Transparent), center, max * 0.7f), max * 0.7f)
        }
        Box(Modifier
            .size(size * 0.42f)
            .graphicsLayer { val scale = breathing?.value ?: 1f; scaleX = scale; scaleY = scale }
            .clip(CircleShape)
            .background(Color(0xFF081230))
            .border(2.dp, tint, CircleShape),
            contentAlignment = Alignment.Center) {
            Image(painterResource(R.drawable.brand_mark), null, Modifier.fillMaxSize(0.72f))
        }
    }
}

@Composable
internal fun IconBadge(icon: ImageVector, color: Color, size: Dp = 44.dp) {
    Box(Modifier
        .size(size)
        .clip(RoundedCornerShape(size * 0.32f))
        .background(color.copy(alpha = 0.16f))
        .border(1.dp, color.copy(alpha = 0.35f), RoundedCornerShape(size * 0.32f)),
        contentAlignment = Alignment.Center) {
        Icon(icon, null, tint = color, modifier = Modifier.size(size * 0.5f))
    }
}

@Composable
internal fun Overline(text: String, modifier: Modifier = Modifier) {
    Text(text.uppercase(java.util.Locale.forLanguageTag("tr")), modifier, style = MaterialTheme.typography.labelMedium,
        color = MaterialTheme.colorScheme.onSurfaceVariant, letterSpacing = 1.2.sp, fontWeight = FontWeight.SemiBold)
}

@Composable
internal fun StatusChip(text: String, color: Color, pulsing: Boolean, modifier: Modifier = Modifier, onClick: (() -> Unit)? = null) {
    Row(modifier
        .clip(RoundedCornerShape(50))
        .background(color.copy(alpha = 0.14f))
        .border(1.dp, color.copy(alpha = 0.35f), RoundedCornerShape(50))
        .then(if (onClick != null) Modifier.clickable(role = Role.Button, onClick = onClick) else Modifier)
        .padding(start = 4.dp, end = 12.dp, top = 2.dp, bottom = 2.dp),
        verticalAlignment = Alignment.CenterVertically) {
        PulseDot(color, pulsing, 8.dp)
        Text(text, style = MaterialTheme.typography.labelLarge, color = MaterialTheme.colorScheme.onSurface)
    }
}

internal fun groups(hex: String) = hex.chunked(4).joinToString(" ")
