package com.sanekxarcs.fixerrors

import android.app.Application
import com.sanekxarcs.fixerrors.data.Store
import com.sanekxarcs.fixerrors.voice.Voice

class App : Application() {
    override fun onCreate() {
        super.onCreate()
        Store.init(this)
        Voice.init(this)
    }
}
