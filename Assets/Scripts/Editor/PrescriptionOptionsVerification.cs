using UnityEngine;
public static class PrescriptionOptionsVerification
{
    public static void Run()
    {
        ClinicalPrescriptionVerification.Run();
        PrescriptionScoreVerification.Run();
        TrainingPauseVerification.Run();
        Debug.Log("PRESCRIPTION_OPTIONS_PASS");
    }
}
