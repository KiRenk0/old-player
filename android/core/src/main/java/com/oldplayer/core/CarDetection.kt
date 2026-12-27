package com.oldplayer.core

/** Detects connected car projection/head-unit clients (Baidu CarLife, Android Auto, HiCar, Carlink/CarWith) and car displays. */
object CarDetection {
    fun carClientLabel(packageName: String?): String? {
        val pkg = packageName?.trim()?.lowercase()?.takeIf { it.isNotEmpty() } ?: return null
        return when {
            pkg.startsWith("com.baidu.carlife") || pkg.contains(".carlife") -> "CarLife"
            pkg == "com.google.android.projection.gearhead" -> "Android Auto"
            pkg.startsWith("com.huawei.hicar") || pkg.contains(".hicar") -> "HiCar"
            pkg.startsWith("com.miui.carlink") ||
                pkg.startsWith("com.iccoa.carlink") ||
                pkg.startsWith("com.oplus.carlink") ||
                pkg.startsWith("com.vivo.car") ||
                pkg.startsWith("com.samsung.android.car") ||
                pkg.contains(".carlink") ||
                pkg.contains(".carwith") -> "Carlink"
            else -> null
        }
    }

    fun isCarClientPackage(packageName: String?): Boolean = carClientLabel(packageName) != null

    fun carDisplayLabel(displayId: Int, displayName: String?): String? {
        if (displayId == 0) return null
        val name = displayName?.trim()?.lowercase()?.takeIf { it.isNotEmpty() } ?: return null
        return when {
            name.contains("carlife") -> "CarLife"
            name.contains("hicar") -> "HiCar"
            name.contains("carlink") || name.contains("carwith") -> "Carlink"
            name.contains("android auto") || name.contains("gearhead") -> "Android Auto"
            name.contains("car") || name.contains("auto") || name.contains("vehicle") || name.contains("headunit") -> "Car Display"
            else -> null
        }
    }
}
