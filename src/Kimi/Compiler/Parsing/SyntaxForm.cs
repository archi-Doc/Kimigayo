// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Parsing;

/// <summary>
/// A form of syntax the parser can expect at a position or find where it is not permitted (docs/dev/DIAGNOSTICS.md §4.4).
/// Each value is a requirement of the Syntax partition, <c>Syntax.&lt;Form&gt;</c>, whose phrase comes from
/// <c>DiagnosticRequirement.tinyhand</c>; a reporting site chooses a value and never writes text.
/// </summary>
public enum SyntaxForm : ushort
{
    /// <summary>The whole grammar; the requirement of lexical and rule checks that name no form.</summary>
    None,

    /// <summary>An expression, including an operand or an argument.</summary>
    Expression,

    /// <summary>A Type.</summary>
    Type,

    /// <summary>A Name.</summary>
    Name,

    /// <summary>The body of a function, a conditional or a loop.</summary>
    Body,

    /// <summary>The end of the line after a complete statement or header.</summary>
    LineEnd,

    /// <summary>A comma between elements.</summary>
    Comma,

    /// <summary>A colon.</summary>
    Colon,

    /// <summary>The closing parenthesis of an open grouping.</summary>
    CloseParenthesis,

    /// <summary>The closing bracket of an open grouping.</summary>
    CloseBracket,

    /// <summary>The closing brace of an open grouping.</summary>
    CloseBrace,

    /// <summary>The closing angle bracket of an open Type argument list.</summary>
    CloseAngleBracket,

    /// <summary>A closing delimiter with no open grouping; the delimiter itself is underlined.</summary>
    UnmatchedCloser,

    /// <summary>An indented body that no header introduces.</summary>
    IndentedBody,

    /// <summary>An opening parenthesis.</summary>
    OpenParenthesis,

    /// <summary>A declaration, which attributes, modifiers and compile-time prefixes introduce.</summary>
    Declaration,

    /// <summary>The Type annotation or the initializer a let or var declaration needs.</summary>
    TypeOrInitializer,

    /// <summary>The initializer a declaration needs: an inferred element Type's, or a static stored Property's.</summary>
    Initializer,

    /// <summary>The get accessor a computed Property or Property requirement declares.</summary>
    Getter,

    /// <summary>An attribute where none is permitted.</summary>
    Attribute,

    /// <summary>The uppercase Name of an attribute.</summary>
    AttributeName,

    /// <summary>A member access, Type argument list or index after an attribute's Name.</summary>
    AttributeSuffix,

    /// <summary>The static keyword used as a modifier.</summary>
    StaticModifier,

    /// <summary>The open modifier on a declaration other than a struct.</summary>
    OpenModifier,

    /// <summary>A modifier on a declaration that takes none; an attribute there is reported as an Attribute.</summary>
    Decoration,

    /// <summary>A function header with more than one of <c>unsafe</c>, <c>virtual</c> and <c>override</c>: a header writes at most one
    /// modifier (SPEC F.3.3).</summary>
    SecondModifier,

    /// <summary>An access word after <c>unsafe</c>, <c>virtual</c> or <c>override</c>: the access specification precedes the modifier
    /// (SPEC F.3.3).</summary>
    AccessAfterModifier,

    /// <summary>A receiver parameter that is repeated, renamed, defaulted or declared outside a struct or Contract.</summary>
    ReceiverParameter,

    /// <summary>A default value or attribute on a Contract requirement's parameter.</summary>
    RequirementParameterDefault,

    /// <summary>A body on a Contract requirement.</summary>
    RequirementBody,

    /// <summary>A qualified Name in a function declaration.</summary>
    QualifiedFunctionName,

    /// <summary>A Name on a function expression.</summary>
    FunctionExpressionName,

    /// <summary>A header element that init does not take.</summary>
    ConstructorHeader,

    /// <summary>A header element a specialization does not take, or the Type arguments it lacks.</summary>
    SpecializationHeader,

    /// <summary>A header element an override does not take (SPEC F.6.3 OverrideDeclaration): Type parameters, the <c>!</c> boundary,
    /// or a parameter's default or attribute.</summary>
    OverrideHeader,

    /// <summary>The base list of a struct with other than one base.</summary>
    BaseList,

    /// <summary>The InheritanceReference of a base clause or a Contract parent (SPEC F.6.1, F.6.2, F.5): a Container path and at most
    /// Origin braces.</summary>
    InheritanceReference,

    /// <summary>A ContractReference (SPEC F.6.2 ContractReference := ContainerReference := ContainerPath, F.5): a Container path and at
    /// most Origin braces, in a ConditionalConformance's head, a grouped Contract and a ContractSelector.</summary>
    ContractReference,

    /// <summary>A grouped Contract after <c>.</c> with its member Name (SPEC F.5 PathSuffix <c>"." "(" ContractReference ")" "." Name</c>).</summary>
    ContractMember,

    /// <summary>The subject of a ConditionalConformance (SPEC F.6.2): <c>Self</c>.</summary>
    ConformanceSubject,

    /// <summary>A ConformanceRequirement (SPEC F.6.2, 8.8.1): atoms joined by <c>and</c>, with no <c>not</c> and no <c>or</c>.</summary>
    ConformanceRequirement,

    /// <summary>An <c>and</c> or <c>or</c> after <c>is not</c> at its level: <c>is not</c> takes one requirement, and a combination is grouped
    /// (SPEC 8.2.2, F.6.2 IsRequirement).</summary>
    UngroupedNegation,

    /// <summary>An extension declaration, which the language does not introduce.</summary>
    ExtensionDeclaration,

    /// <summary>A Container declaration where no Container nests: in an enum, a Contract or an executable block (SPEC 6.1.1).</summary>
    ContainerDeclaration,

    /// <summary>An alias declaration in an enum, a Contract, a conditional conformance or an executable body, or an opening one in any
    /// Container but the source root (SPEC 6.1.1, F.6.1).</summary>
    AliasDeclaration,

    /// <summary>A compile-time directive where no item is selected, such as in a parameter list, an operand or a match arm list (SPEC 19.1).</summary>
    CompileTimeDirective,

    /// <summary>An associate declaration outside a Contract.</summary>
    AssociatedTypeDeclaration,

    /// <summary>A Property declaration in a container that does not take it.</summary>
    PropertyDeclaration,

    /// <summary>The keyword else.</summary>
    ElseKeyword,

    /// <summary>The keyword in of a for header.</summary>
    InKeyword,

    /// <summary>The keyword base of a constructor initializer.</summary>
    BaseKeyword,

    /// <summary>The Type annotation of a parameter.</summary>
    ParameterType,

    /// <summary>An external Name, default value or attribute on a function expression's parameter.</summary>
    FunctionExpressionParameter,

    /// <summary>A positional argument after a named one.</summary>
    PositionalAfterNamed,

    /// <summary>The argument list of a $require or $expect verification.</summary>
    TestVerificationArguments,

    /// <summary>The Type annotation of a computed Property or Property requirement.</summary>
    TypeAnnotation,

    /// <summary>An initializer on a computed Property or Property requirement.</summary>
    ComputedInitializer,

    /// <summary>A has accessor list on a Property that is not a Contract requirement.</summary>
    InlineAccessors,

    /// <summary>A get or set accessor.</summary>
    Accessor,

    /// <summary>An access modifier on a Contract requirement's accessor.</summary>
    AccessorAccessibility,

    /// <summary>The parameter list of a custom accessor or accessor requirement.</summary>
    AccessorParameters,

    /// <summary>A result Type written on an accessor, which its Property's Type or Unit gives.</summary>
    AccessorResult,

    /// <summary>The value parameter of a setter.</summary>
    SetterValueParameter,

    /// <summary>An Origin clause after an executable item, or under a Property, an enum Case or a local, which own none.</summary>
    OriginClause,

    /// <summary>A Constraint prefix after an executable item, or in a destructor's or an accessor's body, which takes none.</summary>
    ConstraintPrefix,

    /// <summary>A Constraint on an ordinary Type slot of the declaration that is written in its Constraint region (SPEC 8.2.1).</summary>
    SlotConstraint,

    /// <summary>A '?' after a bare Semantics shorthand such as 'ref'.</summary>
    SemanticsShorthandSuffix,

    /// <summary>An operation such as 'move' or 'clone' written as a Semantics prefix.</summary>
    OperationAsSemanticsPrefix,

    /// <summary>The argument of '@exchange' or '@swap': one Expression in parentheses, without a label (SPEC F.9.4).</summary>
    UpdateArgument,

    /// <summary>An Origin annotation on the borrow layer of an adaptation target.</summary>
    AdaptationOrigin,

    /// <summary>An Origin annotation anywhere in a runtime Type-test target.</summary>
    RuntimeTypeTestOrigin,

    /// <summary>A postfix suffix after an open adaptation target (SPEC F.9.4): the adaptation is grouped first.</summary>
    OpenTargetSuffix,

    /// <summary>An if expression nested directly in the body of an if.</summary>
    NestedIfExpression,

    /// <summary>The '=>' that introduces a body nested in an expression body.</summary>
    ArrowBody,

    /// <summary>A body-bearing expression such as if, match, for or func in a header.</summary>
    HeaderBodyExpression,

    /// <summary>A try expression as the direct operand of a prefix operator.</summary>
    TryOperand,

    /// <summary>A second range operator in one range.</summary>
    ChainedRange,

    /// <summary>The operand of a '$' prefix: abort(expression) or tryWrite(writer, literal).</summary>
    DollarOperand,

    /// <summary>A compound array length that is not parenthesized.</summary>
    CompoundArrayLength,

    /// <summary>The Function Parameter List before '->'.</summary>
    FunctionParameterList,

    /// <summary>The '->' behind an Origin header with a parenthesized list, or behind a list with Names, which only a Function Type has (SPEC F.5).</summary>
    FunctionArrow,

    /// <summary>A 'length' parameter outside a function's Type parameter list.</summary>
    LengthParameter,

    /// <summary>'var' on the wildcard '_'.</summary>
    WildcardBinding,

    /// <summary>The operation of a capture: move, ref or uniq.</summary>
    CaptureOperation,

    /// <summary>A Constraint in a signature's clause block, or at a Type before <c>is</c> that is no Constraint subject.</summary>
    Constraint,

    /// <summary>The 'of' between a length and an element Type.</summary>
    OfKeyword,

    /// <summary>A literal Pattern: an integer, char, string or bool literal.</summary>
    PatternLiteral,

    /// <summary>A qualified case Pattern.</summary>
    CasePattern,

    /// <summary>A Pattern.</summary>
    Pattern,

    /// <summary>An 'else' that no if body precedes; its own body is read as part of the recovery.</summary>
    ElseWithoutIf,

    /// <summary>The bound of an effect item: confined.</summary>
    EffectBound,

    /// <summary>A slot Name before the ':' of an entry of Origin braces.</summary>
    OriginSlotName,

    /// <summary>An OriginDeclaration (SPEC F.8): the entry of an OriginHeader, a struct's, an enum's or an associated Type's.</summary>
    OriginDeclaration,

    /// <summary>'&amp;&amp;', recognized but no operator (SPEC 2.4, 13.8); logical conjunction is 'and'.</summary>
    AmpersandAmpersand,

    /// <summary>'||', recognized but no operator (SPEC 2.4, 13.8); logical disjunction is 'or'.</summary>
    BarBar,

    /// <summary>'++', recognized but no operator (SPEC F.2.1); an integer Place is incremented by '+= 1'.</summary>
    PlusPlus,

    /// <summary>'--', recognized but no operator (SPEC F.2.1); an integer Place is decremented by '-= 1'.</summary>
    MinusMinus,

    /// <summary>The indented arm list of a match, which is not an executable body (SPEC 14.2, 14.8).</summary>
    MatchArms,

    /// <summary>An unsafe, virtual or override modifier outside a function declaration.</summary>
    VirtualModifier,

    /// <summary>The 'is' between a Constraint subject and its requirement.</summary>
    IsKeyword,

    /// <summary>An integer literal, constant Name or parenthesized integer expression used as an array length.</summary>
    ArrayLength,

    /// <summary>An effect item in a body outside a function's leading region.</summary>
    EffectItem,

    /// <summary>A specialization outside the source root and a group, struct or enum body: in an executable body or a Contract (SPEC 8.13.1, F.6).</summary>
    SpecializationDeclaration,

    /// <summary>The former '=>' of a naming clause: 'as' precedes a parameter's internal Name (SPEC 7.2.1), '=' an alias's target (18.2.1).</summary>
    NamingArrow,

    /// <summary>An 'as' clause whose internal Name is the external one (SPEC 7.2.1).</summary>
    NonRenamingClause,

    /// <summary>An 'as' that names a term where none stands: outside the condition of an if, a while or a require, or in one under anything
    /// but its 'and's (SPEC 14.10.1).</summary>
    NamedTermPosition,
}
