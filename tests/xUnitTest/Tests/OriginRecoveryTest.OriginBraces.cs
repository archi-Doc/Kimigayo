// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public partial class OriginRecoveryTest
{
    [Theory]
    [InlineData("ref{}/i32", "ExpectedSyntax_Kd")]
    [InlineData("ref{own}/i32", "ExpectedSyntax_Kd")]
    [InlineData("ref{a, b}/i32", "DuplicateBorrowOrigin_Kd")]
    [InlineData("ref{a}{b}/i32", "DuplicateBorrowOrigin_Kd")]
    [InlineData("ref{a}/i32 during b", "DuplicateBorrowOrigin_Kd")]
    [InlineData("ref{x: a}/i32", "MisplacedSyntax_Kd")]
    [InlineData("owner{a}/i32", "BorrowOriginSemantics_Kd")]
    [InlineData("View<i32>{x, b: y}", "MisplacedSyntax_Kd")]
    [InlineData("View<i32>{origin}", "ExpectedSyntax_Kd")]
    public void MalformedBracesEstablishNoTypeAndKeepIndependentErrors(string type, string code)
        => this.MalformedAnnotationsEstablishNoTypeAndKeepIndependentErrors(type, code);
}
