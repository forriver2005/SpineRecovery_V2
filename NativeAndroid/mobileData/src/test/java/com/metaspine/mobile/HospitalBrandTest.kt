package com.metaspine.mobile

import com.metaspine.mobile.data.WorkstationBinding
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class HospitalBrandTest {
    private val binding = WorkstationBinding("workstation", "hospital-a", "医院 A", "hospital-a", "a".repeat(64))

    @Test fun genericBuildNeverShowsCrest() {
        val generic = HospitalBrand(JSONObject())
        assertFalse(generic.matches(null))
        assertFalse(generic.matches(binding))
    }

    @Test fun onlyShowSelectedCrestBeforeBindingOrForMatchingWorkstation() {
        val brand = HospitalBrand(JSONObject().put("hospitalKey", "hospital-a")
            .put("displayName", "示例医院").put("aliases", JSONArray().put("医院 A")).put("logo", "encoded"))
        assertTrue(brand.matches(null))
        assertTrue(brand.matches(binding))
        assertTrue(brand.matches(binding.copy(hospitalName = "示例医院")))
        assertFalse(brand.matches(binding.copy(hospitalKey = "hospital-b")))
        assertFalse(brand.matches(binding.copy(hospitalName = "另一家医院")))
    }
}
