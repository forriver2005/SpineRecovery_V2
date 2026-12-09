using SpineRecovery.App;
using UnityEngine.SceneManagement;

// Observes the model's result; the 5IMU calibration flow remains the authority.
internal static class FiveImuCalibrationSync
{
    internal static void Observe(FiveImuVmcSession.Frame frame)
    {
        var training = AppBootstrap.Instance?.Training;
        if (training?.CurrentPlan == null || string.IsNullOrEmpty(frame?.calibrationSyncJson)) return;
        string action = FiveImuVmcSession.ActionForScene(SceneManager.GetActiveScene().name);
        if (action == null || frame.actionState?.action != action) return;
        NativeMobileService.Call("publishModelCalibration", training.CurrentPlan.sessionId,
            training.IsV2Prescription ? training.CurrentPrescriptionItemNumber - 1 : 0, frame.calibrationSyncJson);
    }

    internal static void Clear() => NativeMobileService.Call("clearModelCalibration");
}
