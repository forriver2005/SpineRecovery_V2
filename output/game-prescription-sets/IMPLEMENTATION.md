# Game-only prescription execution

Baseline: MetaspineApp 4d23755, with Gaming 07e1e5d's auto-start changes integrated locally. No doctor repository, NativeAndroid, Assets/Scripts/App, or SpineFlowTrainingSession production code edits.

The game-only PrescriptionGameSets adapter reads the existing immutable phone dose. Each game uses one set's repetitions through GameVolume; the original phone plan retains its sets and reps. Already-expanded side-bridge steps have sets=1 and are not expanded again.

After each naturally completed set, gameplay stops for 30 real seconds. Intermediate results cannot navigate away or mark the phone step complete. After rest the normal preparation screen returns and starts its existing 10-second ready-only countdown. The final set also has a 30-second rest gate before the original ContinuePrescription call. The visible Skip Rest button explicitly ends either an intermediate or final rest. Intermediate skips return to normal preparation (including fresh input and the 10-second auto-start); final skips allow the existing Continue entry. Internal GameWorkoutSession sequences expose the same button and consume the skip request on the next frame. This enforces the minimum rest before normal questionnaire/next-action transitions without editing App navigation.

FinalTrainingScore snapshots freeze completed-set evidence. The aggregate combines evidence and original game durations, excluding rest. Only the complete aggregate emits Settled to the unchanged SpineFlowTrainingSession. The final completion count is sets*reps; intermediate sets do not mark completion. Repeated completion callbacks are ignored. Temporary stops discard the unfinished attempt while retaining already completed sets; existing App skip/exit can capture the current aggregate via its unchanged API.

The coach-action controller, doctor sources, NativeAndroid sources, app prescription service, navigation, schema and protocol remain unchanged. Game-only adapters read and execute the existing phone dose.

Scope boundary: upstream star-hold catalog omissions are unchanged. App-owned skip/end navigation can intentionally bypass normal game settlement/rest; intercepting those would require App-side changes. Runtime integration uses current App sources unchanged; it does not imply the remote App branch or installed APK has been updated.

Validation outputs in this folder describe actual test results. Synthetic accepted five-IMU model output drives the real loopback UDP and avatar path. Local prescription conversion/result contract checks do not prove physical sensors, Android process startup, network transport retry or hospital delivery.
The visible “跳过休息” option is available during each 30-second rest, including the final set. Skipping ends only the current rest; an unfinished prescription returns to preparation and still requires current calibration/data plus the normal 10-second auto-start. Final-rest skip opens the existing Continue/feedback route. Standalone GameWorkoutSession rests use the same button and remain at 30 seconds unless explicitly skipped.

## Latest verification additions

- `GameWorkoutRestSkipVerification.Run`: standalone action-string rest skip via the rendered result button; second set still starts through the normal workflow.
- `PrescriptionGameSetsVerification.RunSkipping`: all rest gates in the four-action, nine-set integrated course were explicitly skipped; readiness, 10-second auto-start, result count, questionnaires and final completion remained correct.
- `PrescriptionGameSetsVerification.RunLimb`: one same-action app item with two separately expanded Bird Dog game sets; the first rest was skipped, the next rest was served in full, and Dead Bug and Lying Cat actions and surveys completed.
- Result data passed through the unchanged app Kotlin conversion and unchanged doctor `validateResult`; it completed with four unique item results and game repetition totals 2, 4, 2, 1. This is offline protocol validation, not a real hospital network upload.
- Score snapshot verification confirms per-set evidence is frozen before scorer reset, weighted hold totals aggregate, rest is excluded from credited duration, insufficient sensor evidence remains unscored, and final publication fires once.
- `MainIntegrationVerification`: 227 checks; `ClinicalPrescriptionVerification`: 605 checks.
