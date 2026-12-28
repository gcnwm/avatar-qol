using com.hhotatea.avatar_pose_library.model;
using UnityEditor.Animations;

namespace com.hhotatea.avatar_pose_library.logic
{
    public static class AnimatorBuilder
    {
        public static AnimatorController BuildTrackingAnimator(AvatarPoseData poseLibrary, bool writeDefault)
        {
            return VirtualAnimatorBuilder.BuildStandaloneTrackingAnimator(poseLibrary, writeDefault);
        }

        public static AnimatorController BuildLocomotionAnimator(AvatarPoseData poseLibrary, bool writeDefault)
        {
            return BuildLocomotionAnimator(poseLibrary, writeDefault, new MotionBuilder.ClipAnalysisCache());
        }

        internal static AnimatorController BuildLocomotionAnimator(
            AvatarPoseData poseLibrary, bool writeDefault, MotionBuilder.ClipAnalysisCache clipCache)
        {
            return VirtualAnimatorBuilder.BuildStandaloneLocomotionAnimator(poseLibrary, writeDefault, clipCache);
        }

        public static AnimatorController BuildFxAnimator(AvatarPoseData poseLibrary, bool writeDefault)
        {
            return BuildFxAnimator(poseLibrary, writeDefault, new MotionBuilder.ClipAnalysisCache());
        }

        internal static AnimatorController BuildFxAnimator(
            AvatarPoseData poseLibrary, bool writeDefault, MotionBuilder.ClipAnalysisCache clipCache)
        {
            return VirtualAnimatorBuilder.BuildStandaloneFxAnimator(poseLibrary, writeDefault, clipCache);
        }
    }
}
