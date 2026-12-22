package com.sanekxarcs.fixerrors

import android.app.Application
import com.sanekxarcs.fixerrors.data.Store

class App : Application() {
    override fun onCreate() {
        super.onCreate()
        Store.init(this)
    }
}
