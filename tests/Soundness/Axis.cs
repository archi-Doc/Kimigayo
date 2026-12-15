// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

/// <summary>The axes of frame P, in the order in which a combination is completed and its columns are written.</summary>
internal enum Axis
{
    /// <summary>Which Type construction states "b outlives e".</summary>
    Source,

    /// <summary>Where in the lender's contract that Type stands.</summary>
    Position,

    /// <summary>The form of the contract and the operation that reaches it.</summary>
    Use,

    /// <summary>How the lent borrow leaves the lender.</summary>
    Route,

    /// <summary>The borrow layer over the Source's Type.</summary>
    Layer,

    /// <summary>What stands around the layered Type.</summary>
    Parts,

    /// <summary>The form of the short borrow's input.</summary>
    Lent,

    /// <summary>The argument at an input that states the relation.</summary>
    Evidence,

    /// <summary>The function in which the use stands.</summary>
    Caller,

    /// <summary>How the short storage ends.</summary>
    Death,
}
