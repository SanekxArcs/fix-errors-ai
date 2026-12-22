package com.sanekxarcs.fixerrors.service

import android.annotation.SuppressLint
import android.app.PendingIntent
import android.content.Intent
import android.os.Build
import android.provider.Settings
import android.service.quicksettings.Tile
import android.service.quicksettings.TileService
import com.sanekxarcs.fixerrors.data.Store

/** A quick settings tile that shows and hides the floating button. */
class ButtonTile : TileService() {

    override fun onCreate() {
        super.onCreate()
        Store.init(applicationContext)
    }

    private fun hiddenForNow() = Store.hiddenUntil > System.currentTimeMillis()

    override fun onStartListening() = refresh()

    override fun onClick() {
        if (!FixAccessibilityService.isEnabled(this)) {
            openAccessibilitySettings()
            return
        }
        val show = !Store.settings.bubbleEnabled || hiddenForNow()
        Store.settings = Store.settings.copy(bubbleEnabled = show)
        if (show) Store.hiddenUntil = 0
        refresh()
    }

    private fun refresh() {
        val tile = qsTile ?: return
        val on = FixAccessibilityService.isEnabled(this)
        tile.state = if (on && Store.settings.bubbleEnabled && !hiddenForNow()) Tile.STATE_ACTIVE else Tile.STATE_INACTIVE
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            tile.subtitle = when {
                !on -> "Not set up"
                !Store.settings.bubbleEnabled -> "Off"
                hiddenForNow() -> "Hidden for now"
                else -> "On"
            }
        }
        tile.updateTile()
    }

    @SuppressLint("StartActivityAndCollapseDeprecated")
    private fun openAccessibilitySettings() {
        val intent = Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        runCatching {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
                startActivityAndCollapse(PendingIntent.getActivity(this, 0, intent, PendingIntent.FLAG_IMMUTABLE))
            } else {
                @Suppress("DEPRECATION")
                startActivityAndCollapse(intent)
            }
        }
    }
}
