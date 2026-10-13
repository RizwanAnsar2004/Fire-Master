using Firebase.Management.Exceptions;

namespace Firebase.Management.Models
{
    /// <summary>What happened to one person in <c>Projects.AddFirebaseAdminsAsync</c>.</summary>
    public enum AdminGrantOutcome
    {
        /// <summary>The member was made a Firebase admin.</summary>
        Added,

        /// <summary>The member already was one; nothing was written for them.</summary>
        AlreadyAdmin,

        /// <summary>Google refused this member (see <see cref="AdminGrantResult.Error"/>); the others were still processed.</summary>
        Refused,
    }

    /// <summary>The outcome for one member of <c>Projects.AddFirebaseAdminsAsync</c>.</summary>
    public sealed class AdminGrantResult
    {
        /// <summary>Creates a result.</summary>
        public AdminGrantResult(string member, AdminGrantOutcome outcome, FirebaseManagementException? error = null)
        {
            Member = member;
            Outcome = outcome;
            Error = error;
        }

        /// <summary>The IAM principal, e.g. <c>user:owner@example.com</c>.</summary>
        public string Member { get; }

        /// <summary>What happened.</summary>
        public AdminGrantOutcome Outcome { get; }

        /// <summary>Why Google refused the member — a <see cref="MemberNotFoundException"/> or <see cref="MemberNotAllowedException"/>.</summary>
        public FirebaseManagementException? Error { get; }

        /// <inheritdoc />
        public override string ToString() => Error == null ? $"{Member}: {Outcome}" : $"{Member}: {Outcome} ({Error.GetType().Name}: {Error.Message})";
    }
}
