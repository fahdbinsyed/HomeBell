using HomeBell.BuildingBlocks.Domain.Contract;

namespace HomeBell.BuildingBlocks.Application;

/// <summary>How guardians sign in on this deployment (section <c>GuardianSignIn</c>, ADR-0021). Read by Identity and Guardians.</summary>
public sealed class GuardianSignInSettings
{
    public string Method { get; set; } = GuardianSignInMethod.Otp;

    /// <summary>Start of sign-in links and QR codes. Ends with <c>#</c>: the secret never reaches a web server.</summary>
    public string LinkBase { get; set; } = "https://homebell.app/sign-in#";

    public bool SchoolCodes => Method == GuardianSignInMethod.SchoolCode;

    /// <summary>SIGN_IN_METHOD_DISABLED unless this deployment uses <paramref name="method"/>.</summary>
    public void Require(string method)
    {
        if (Method != method)
        {
            throw Problem.Of(ErrorCodes.SignInMethodDisabled);
        }
    }
}
