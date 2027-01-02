import * as assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import * as path from 'node:path';
import { before, test } from 'node:test';
import { IGrammar } from 'vscode-textmate';
import { loadGrammar, repositoryRoot, Token, tokenize } from './textmate';

let kimi: IGrammar;
let markdown: IGrammar;
before(async () => {
  kimi = await loadGrammar('source.kimi');
  markdown = await loadGrammar('text.html.markdown');
});

function hasScope(token: Token, scope: string): boolean {
  return token.scopes.some(name => name === scope || name.startsWith(scope + '.'));
}

/** Tokens covering the occurrence-th single-line `fragment` of `source`. */
function covering(grammar: IGrammar, source: string, fragment: string, occurrence: number): Token[] {
  let index = -1;
  for (let i = 0; i <= occurrence; i++) {
    index = source.indexOf(fragment, index + 1);
    assert.notEqual(index, -1, `${JSON.stringify(fragment)} occurrence ${occurrence} is not in ${JSON.stringify(source)}`);
  }
  const lines = source.slice(0, index).split(/\r\n|\r|\n/);
  const line = lines.length - 1;
  const start = lines[line].length;
  const end = start + fragment.length;
  const tokens = tokenize(grammar, source).tokens.filter(token => token.line === line && token.start < end && token.end > start);
  assert.ok(tokens.length > 0);
  return tokens;
}

function describe(token: Token): string {
  return `${JSON.stringify(token.text)} has ${token.scopes.join(' ')}`;
}

/** Assert that every token of the fragment has `scope` or one of its subscopes. */
function expectScope(source: string, fragment: string, scope: string, occurrence = 0, grammar = kimi): void {
  for (const token of covering(grammar, source, fragment, occurrence)) {
    assert.ok(hasScope(token, scope), `In ${JSON.stringify(source)}, ${describe(token)}; expected ${scope}`);
  }
}

/** Assert that no token of the fragment has `scope` or one of its subscopes. */
function expectNoScope(source: string, fragment: string, scope: string, occurrence = 0, grammar = kimi): void {
  for (const token of covering(grammar, source, fragment, occurrence)) {
    assert.ok(!hasScope(token, scope), `In ${JSON.stringify(source)}, ${describe(token)}; unexpected ${scope}`);
  }
}

/** The backquoted word spellings in the second column of the table whose header starts with `header`. */
function specTableSpellings(markdownText: string, header: string): string[] {
  const lines = markdownText.split(/\r?\n/);
  const start = lines.findIndex(line => line.startsWith(`| ${header}`));
  assert.notEqual(start, -1, `SPEC table ${header} is missing`);
  const spellings: string[] = [];
  for (const line of lines.slice(start + 2)) {
    if (!line.startsWith('|')) {
      break;
    }
    const cell = line.split('|')[2];
    for (const match of cell.matchAll(/`([\p{L}_][\p{L}\p{N}_]*)`/gu)) {
      spellings.push(match[1]);
    }
  }
  return spellings;
}

test('colors every reserved word of SPEC F.3.1 as a keyword', () => {
  const lexical = readFileSync(path.join(repositoryRoot, 'docs/spec/appendices/F-syntax-summary.md'), 'utf8');
  const reserved = specTableSpellings(lexical, 'Reserved class');
  assert.ok(reserved.length >= 50, `only ${reserved.length} reserved keywords were read from the SPEC table`);
  const keywordScopes = ['keyword', 'storage', 'constant.language', 'variable.language', 'support.type.primitive'];
  for (const word of reserved) {
    for (const token of covering(kimi, word, word, 0)) {
      assert.ok(keywordScopes.some(scope => hasScope(token, scope)), `Reserved ${describe(token)}`);
    }
  }
});

test('colors comments and documentation', () => {
  const documentation = '    /// Returns `values[0]` when present.';
  expectScope(documentation, '///', 'comment.line.documentation');
  expectScope(documentation, 'Returns', 'comment.line.documentation');
  expectScope(documentation, '`values[0]`', 'markup.inline.raw');
  expectScope('//// Not documentation', 'Not', 'comment.line.double-slash');
  expectNoScope('//// Not documentation', 'Not', 'comment.line.documentation');
  expectScope('let x = 1 /// trailing', 'trailing', 'comment.line.double-slash');
  expectNoScope('let x = 1 /// trailing', 'trailing', 'comment.line.documentation');
  expectScope('let total = 1 /* inline */ + 2', 'inline', 'comment.block');
  expectNoScope('let total = 1 /* inline */ + 2', '2', 'comment');
  // Block comments end at the first terminator and do not nest.
  expectScope('/* first\n/* second */ code', 'second', 'comment.block');
  expectNoScope('/* first\n/* second */ code', 'code', 'comment');
});

test('colors strings, interpolation and escapes', () => {
  const interpolated = '"Total: \\(price * (quantity + 1)) units\\n"';
  expectScope(interpolated, 'Total', 'string.quoted.double');
  expectScope(interpolated, '\\(', 'punctuation.section.embedded.begin');
  expectScope(interpolated, 'price', 'meta.embedded.line');
  expectScope(interpolated, '1', 'constant.numeric');
  expectScope(interpolated, ')', 'punctuation.section.parens.end');
  expectScope(interpolated, ')', 'punctuation.section.embedded.end', 1);
  expectScope(interpolated, 'units', 'string.quoted.double');
  expectNoScope(interpolated, 'units', 'meta.embedded');
  expectScope(interpolated, '\\n', 'constant.character.escape');
  // A string nested in an interpolation does not end the outer string.
  const nested = '"a \\("b)" + c) d" + e';
  expectScope(nested, 'b)', 'string.quoted.double', 0);
  expectScope(nested, 'c', 'meta.embedded.line');
  expectScope(nested, 'd', 'string.quoted.double');
  expectNoScope(nested, 'e', 'string');
  expectScope('"\\u(1f600)\\e"', '\\u(1f600)', 'constant.character.escape');
  expectScope('"\\u(0x41)"', '\\u(0x41)', 'invalid.illegal.escape');
  expectScope('"\\u()"', '\\u()', 'invalid.illegal.escape');
  expectScope('"\\q"', '\\q', 'invalid.illegal.escape');
  expectNoScope('"" + empty', 'empty', 'string');
  expectScope('"\nfirst line\n" + x', 'first line', 'string.quoted.double');
  expectNoScope('"\nfirst line\n" + x', 'x', 'string');
});

test('colors raw strings by their delimiter length', () => {
  expectScope('"""C:\\Users\\name"""', '\\Users', 'string.quoted.raw');
  expectNoScope('"""C:\\Users\\name"""', '\\Users', 'constant.character.escape');
  expectScope('""""The token """ appears here."""" + rest', 'appears', 'string.quoted.raw');
  expectNoScope('""""The token """ appears here."""" + rest', 'rest', 'string');
  // A longer terminating run keeps its first quotes as content.
  expectScope('"""text"""" + rest', 'text"', 'string.quoted.raw');
  expectNoScope('"""text"""" + rest', 'rest', 'string');
  expectScope('"""\n\\(not interpolation)\n""" + rest', 'not interpolation', 'string.quoted.raw');
  expectNoScope('"""\n\\(not interpolation)\n""" + rest', 'not interpolation', 'meta.embedded');
  expectNoScope('"""\n\\(not interpolation)\n""" + rest', 'rest', 'string');
});

test('colors character literals', () => {
  expectScope("let quote = '\\'' + next", "'\\''", 'string.quoted.single');
  expectScope("let quote = '\\'' + next", "\\'", 'constant.character.escape');
  expectNoScope("let quote = '\\'' + next", 'next', 'string');
  expectScope("let euro = '€'", '€', 'string.quoted.single');
});

test('colors number literals and Tuple indices', () => {
  for (const literal of ['0x_FF', '0b__101__', '0o17', '1_000', '1.5e-3', '123_']) {
    expectScope(`let n = ${literal}`, literal, 'constant.numeric');
  }
  expectScope('pair.0.1', '0', 'constant.numeric.integer.tuple-index');
  expectScope('pair.0.1', '.', 'punctuation.accessor', 1);
  expectScope('pair.0.1', '1', 'constant.numeric.integer.tuple-index');
  expectScope('let x = 1.', '.', 'punctuation.accessor');
  expectScope('0..5', '..', 'keyword.operator.range');
  expectScope('a..1.5', '1.5', 'constant.numeric.decimal');
  expectNoScope('let point2 = 1', 'point2', 'constant.numeric');
});

test('colors declarations, Types and calls', () => {
  const header = 'public func insert<P>(self: uniq/Self, index: P, value: T) -> Option<ref{self}/T>';
  expectScope(header, 'public', 'storage.modifier.access');
  expectScope(header, 'func', 'storage.type.function');
  expectScope(header, 'insert', 'entity.name.function');
  expectScope(header, 'P', 'entity.name.type');
  expectScope(header, 'self', 'variable.language.self');
  expectScope(header, 'uniq', 'storage.modifier.semantics');
  expectScope(header, '/', 'punctuation.separator.semantics');
  expectScope(header, 'Self', 'variable.language.self');
  expectScope(header, 'Option', 'entity.name.type');
  expectNoScope(header, 'index', 'entity.name');
  expectScope('public struct Array<T>', 'Array', 'entity.name.type');
  expectScope('public struct Array<T>', 'struct', 'storage.type.declaration');
  expectScope('rootgroup Program', 'Program', 'entity.name.type');
  expectScope('public computed length: isize', 'length', 'variable.other.property');
  expectScope('public computed length: isize', 'isize', 'support.type.primitive');
  expectScope('alias Output = ::Kimi.Console', 'Output', 'entity.name.type.alias');
  expectScope('alias Output=Kimi.Console', 'Output', 'entity.name.type.alias');
  expectNoScope('alias Output => ::Kimi.Console', 'Output', 'entity.name.type.alias');
  const items = 'public alias Items = Array<S.Item>';
  expectScope(items, 'public', 'storage.modifier.access');
  expectScope(items, 'alias', 'storage.type.alias');
  expectScope(items, 'Items', 'entity.name.type.alias');
  expectScope(items, 'Array', 'entity.name.type');
  const nested = 'struct Point\n    alias Number = ref{static}/f64';
  expectScope(nested, 'alias', 'storage.type.alias');
  expectScope(nested, 'Number', 'entity.name.type.alias');
  expectScope(nested, 'ref', 'storage.modifier.semantics');
  expectScope(nested, 'f64', 'support.type.primitive');
  expectScope('func scale(value: i32 ! by as factor: i32) -> i32 => value * factor', 'as', 'keyword.other.naming');
  expectScope('alias Kimi.Windows', 'alias', 'storage.type.alias');
  expectScope('self.insertAt(position, value@move)', 'insertAt', 'entity.name.function.call');
  expectScope('self.insertAt(position, value@move)', 'move', 'keyword.operator.expression.explicit');
  expectScope('let pair = make<Option<T>>(x)', 'make', 'entity.name.function.call');
  expectScope('let total = 合計(values)', '合計', 'entity.name.function.call');
  expectScope('let value = Ärger.create()', 'Ärger', 'entity.name.type');
  expectNoScope('let value = 合計', '合計', 'entity.name');
  expectScope('ArrayIterator<T>.init(storage)', 'init', 'keyword.other.construction');
  expectScope('Self is Copy when T is Copy', 'when', 'keyword.other.when');
  expectScope('Self is Copy when T is Copy', 'is', 'keyword.operator.expression');
});

test('colors the requirements of a generic list', () => {
  // A requirement stands on its slot (SPEC 8.2.1), so one line may have several; the pair beside them has none there.
  const func = 'public func put<A is Source and Keeper<A>, s/T, B is not Copy>(first: A, second: s/T, third: B)';
  const struct = 'struct Table<K is Equatable, s/T, V is (Copy or Owned)> {origin source}';
  const lines = 'func each<\n    F is Callable<(ref/T) -> bool>,\n    T is Copy\n    and Owned,\n>(use: ref/F)';
  for (const source of [func, struct, lines]) {
    expectScope(source, 'is', 'keyword.operator.expression', 0);
    expectScope(source, 'is', 'keyword.operator.expression', 1);
  }
  for (const [source, word] of [[func, 'and'], [func, 'not'], [struct, 'or'], [lines, 'and']] as const) {
    expectScope(source, word, 'keyword.operator.expression.logical');
  }
  for (const [source, names] of [[func, ['A', 'Source', 'Keeper', 'T', 'B', 'Copy']], [struct, ['K', 'Equatable', 'V', 'Copy', 'Owned']], [lines, ['F', 'Callable', 'T', 'Copy', 'Owned']]] as const) {
    for (const name of names) {
      expectScope(source, name, 'entity.name.type');
    }
  }
  expectScope(func, 'put', 'entity.name.function');
  expectScope(struct, 'origin', 'keyword.other.origin');
  // The binder of a pair is a plain Name, as every other Name in lower case.
  assert.deepEqual(covering(kimi, struct, 's', 2).flatMap(token => token.scopes), ['source.kimi']);
});

test('colors enum Case references', () => {
  expectScope('    .Some(let position) => position', 'Some', 'variable.other.enummember');
  expectScope('    .Some(let position) => position', 'let', 'storage.type.binding');
  expectScope('return .None', 'None', 'variable.other.enummember');
  expectScope('let none = Option<i32>.None', 'None', 'entity.name.type');
  expectNoScope('let none = Option<i32>.None', 'None', 'variable.other.enummember');
});

test('colors contextual keywords only in their contexts', () => {
  expectScope('for (key, value) in pairs', 'in', 'keyword.control.in');
  expectScope('for (key, value) in pairs', 'for', 'keyword.control');
  expectScope('let saved = label work: do', 'label', 'keyword.control.label');
  expectScope('let saved = label work: do', 'work', 'entity.name.label');
  expectScope('let saved = label work: do', 'do', 'keyword.control');
  expectScope('exit to work value', 'to', 'keyword.control.to');
  expectScope('exit to work value', 'work', 'entity.name.label');
  expectScope('let words: [2 of string] = ["a", "b"]', 'of', 'keyword.other.of');
  expectScope('let words: [2 of string] = ["a", "b"]', '2', 'constant.numeric');
  expectScope('let filled = [N of _]', 'of', 'keyword.other.of');
  expectScope('let filled = [N of _]', '_', 'variable.language.wildcard');
  expectScope('func sum<length N>(values: [N of i32]) -> i32', 'length', 'storage.modifier.length');
  expectScope('    b outlives a.source', 'outlives', 'keyword.other.origin');
  expectScope('    b.source outlives static', 'outlives', 'keyword.other.origin');
  expectScope('    b.source outlives static', 'static', 'keyword.other.origin.static');
  expectScope('    static outlives a', 'static', 'keyword.other.origin.static');
  expectScope('    static outlives a', 'outlives', 'keyword.other.origin');
  expectScope('    static and b outlives a', 'static', 'keyword.other.origin.static');
  expectScope('    (a and b) outlives c', 'outlives', 'keyword.other.origin');
  expectScope('    c outlives (a and b)', 'outlives', 'keyword.other.origin');
  expectScope('    outlives(b)', 'outlives', 'entity.name.function.call');
  expectNoScope('    origin b outlives a', 'origin', 'keyword');
  expectScope('    specialize func tryResolve<isize>(self: isize) -> bool', 'specialize', 'storage.modifier.specialize');
  expectScope('    specialize func tryResolve<isize>(self: isize) -> bool', 'tryResolve', 'entity.name.function');
  expectScope('static let limit: i32 = 1', 'static', 'storage.modifier.static');
  expectScope('unsafe func release()', 'unsafe', 'storage.modifier.unsafe');
  expectScope('    unsafe', 'unsafe', 'storage.modifier.unsafe');
  expectScope('defer => unsafe => releaseRaw(pointer)', 'unsafe', 'storage.modifier.unsafe');
  expectScope('let first = 1 + unsafe => *pointer', 'unsafe', 'storage.modifier.unsafe');
  expectScope('if (unsafe => *pointer) > 0 => work()', 'unsafe', 'storage.modifier.unsafe');
  expectScope('    get', 'get', 'storage.type.accessor');
  expectScope('    private set', 'set', 'storage.type.accessor');
  expectScope('    private set', 'private', 'storage.modifier.access');
  expectScope('        get(self: ref/Self) => self.storedValue', 'get', 'storage.type.accessor');
  expectScope('    get()', 'get', 'storage.type.accessor');
  expectScope('    associate Iterable.IteratorType{origin source} is ArrayIterator<T>{source}', 'associate', 'storage.type.associate');
  expectScope('    T is owning', 'owning', 'storage.modifier.semantics.category');
  // Elsewhere the same words are ordinary Names.
  // A function result is a Type (SPEC 7.1), so `place` after `->` is an ordinary Name too.
  expectNoScope('func index(self: ref/Self) -> place ref{self}/V', 'place', 'storage');
  const names = 'let total = origin + own + when + place + length + of + static';
  for (const word of ['origin', 'own', 'when', 'place', 'length', 'of', 'static']) {
    expectNoScope(names, word, 'keyword');
    expectNoScope(names, word, 'storage');
  }
  expectScope('    get(index)', 'get', 'entity.name.function.call');
  expectNoScope('let owner = ref + raw', 'owner', 'storage');
  expectNoScope('let owner = ref + raw', 'ref', 'storage');
  expectNoScope('let total = value', 'value', 'storage');
});

test('colors Origin braces', () => {
  const header = 'func pick {origin near} (a: ref{near}/i32, b: ref{b.at}/i32) -> Pair{left: near and a, right: static}?';
  expectScope(header, 'ref', 'storage.modifier.semantics', 1);
  expectScope(header, '{', 'punctuation.section.braces.begin');
  expectScope(header, 'origin', 'keyword.other.origin');
  expectScope(header, '}', 'punctuation.section.braces.end');
  expectScope(header, '/', 'punctuation.separator.semantics', 1);
  expectScope(header, 'and', 'keyword.operator.expression.logical');
  expectScope(header, 'static', 'keyword.other.origin.static');
  expectScope(header, '?', 'keyword.operator.optional');
  // The Name of an Origin and the label of a slot stay plain, as every value Name and argument label.
  for (const [name, occurrence] of [['near', 0], ['near', 1], ['left', 0]] as const) {
    assert.deepEqual(covering(kimi, header, name, occurrence).flatMap(token => token.scopes), ['source.kimi']);
  }
  expectScope('struct Join<T> {origin left, origin right}', 'origin', 'keyword.other.origin', 1);
  expectScope('let kept: Option<ref{origin k}/i32> = .None', 'origin', 'keyword.other.origin');
  // The header of a callable stands before its inputs.
  for (const [line, keyword, scope] of [
    ['func cheapest {origin a} (shops: ref/Array<ref{a}/Prices>) -> ref{a}/i32', 'func', 'storage.type.function'],
    ['    public init {origin o} (list: ref/Array<ref{o}/i32>)', 'init', 'keyword.other.construction'],
    ['        set {origin v} (self: uniq/Self, value: Pair{left: v, right: v})', 'set', 'storage.type.accessor'],
  ] as const) {
    expectScope(line, keyword, scope);
    expectScope(line, 'origin', 'keyword.other.origin');
    expectScope(line, '{', 'punctuation.section.braces.begin');
    expectScope(line, '}', 'punctuation.section.braces.end');
  }
  expectNoScope('let tail: ref{own}/T', 'own', 'keyword');
  expectScope('func f(x: s{self}/T)', '/', 'punctuation.separator.semantics');
  expectScope('func f(x: ref{(a and b)}/T)', '/', 'punctuation.separator.semantics');
  expectScope('func f(x: s{self}/T)', 'self', 'variable.language.self');
  expectScope('    associate LentItem{origin step} for uniq{step}/Self', 'uniq', 'storage.modifier.semantics');
  expectScope('    associate LendingIterator.LentItem{_} is Item', '_', 'variable.language.wildcard');
  // A path goes on after the braces: what follows is a Type, not an enum Case.
  expectScope('T.(Source).Item is Cursor{y}.Item', 'Item', 'entity.name.type', 1);
  expectScope('T.(Holds).View{a}', 'View', 'entity.name.type');
  expectScope('let c = Cursor{r}.init(r)', 'init', 'keyword.other.construction');
});

test('leaves braces, Names and lines beside Origin braces alone', () => {
  expectNoScope('let text = "{origin own}"', 'origin own', 'keyword');
  expectNoScope('// ref{origin a}/T', 'origin', 'keyword');
  expectNoScope('let x = f(own, origin and ready)', 'own', 'keyword');
  expectNoScope('let x = f(own, origin and ready)', 'origin', 'keyword');
  expectNoScope('let owner = ref + raw', 'raw', 'storage');
  expectNoScope('func f(x: s{owner}/T)', 'owner', 'keyword');
  // A comment and the end of an interpolation stay outside the pair.
  expectScope('struct View<T> {origin a}// note', '// note', 'comment');
  expectScope('struct View<T> {origin a // the source}', '}', 'comment');
  assert.ok(tokenize(kimi, 'let text = "\\(Cursor{) of x}"').closed);
  // Division after an adaptation target, with the spaces of STYLE.
  expectScope('let y = x@Vec<f32>{a} / z', '/', 'keyword.operator.arithmetic');
  // An open pair of braces changes no other line.
  const open = 'struct View<T> {origin\n    static let limit: i32 = 1';
  expectScope(open, 'static', 'storage.modifier.static');
  assert.ok(tokenize(kimi, open).closed);
  // Braces over several lines: a declaration that is a line of its own, or its line's first part.
  expectScope('struct Join {\n    origin left,\n    origin right\n}', 'origin', 'keyword.other.origin', 1);
  expectScope('struct Join {origin left,\n    origin right}', 'origin', 'keyword.other.origin', 1);
});

test('colors noinit only as the whole unparenthesized declaration initializer', () => {
  for (const declaration of ['var values: [2 of i32] = noinit', 'let values = noinit', 'unsafe => var values: [2 of bool] = noinit // write before reading']) {
    expectScope(declaration, 'noinit', 'keyword.other.noinit');
  }
  for (const expression of ['let noinit = 3', 'let value = (noinit)', 'let value = group.noinit', 'let value = noinit + 1', 'value = noinit', 'use(noinit)', '// var value = noinit', 'let text = "noinit"']) {
    expectNoScope(expression, 'noinit', 'keyword.other.noinit');
  }
  expectScope('var values: [_ of i32] = noinit', '_', 'variable.language.wildcard');
  expectScope('var values: [2 of i32] = noinit', '2', 'constant.numeric');
});

test('colors directives, Attributes, explicit operations and Composition Root operations', () => {
  expectScope('#if windows', '#if', 'keyword.control.directive');
  expectScope('    #case _', '#case', 'keyword.control.directive');
  expectScope('    #case _', '_', 'variable.language.wildcard');
  expectScope('#switch', '#switch', 'keyword.control.directive');
  expectScope('#Test', 'Test', 'entity.other.attribute-name');
  expectScope('#LibraryImport("kernel32", "QueryPerformanceCounter")', 'LibraryImport', 'entity.other.attribute-name');
  expectScope('#LibraryImport("kernel32", "QueryPerformanceCounter")', 'kernel32', 'string.quoted.double');
  expectScope('$abort("unexpected")', '$abort', 'support.function.builtin');
  expectScope('hash ^ b@wrap<Wrapping<u32>>', 'wrap', 'keyword.operator.expression.explicit');
  expectScope('hash ^ b@wrap<Wrapping<u32>>', 'Wrapping', 'entity.name.type');
  expectScope('return values[0]@ref', 'ref', 'storage.modifier.semantics');
  expectScope('let pointer = value@raw', 'raw', 'keyword.operator.expression.explicit');
  expectScope('let shared = handle@clone', 'clone', 'keyword.operator.expression.explicit');
  expectScope('let weak = handle@downgrade', 'downgrade', 'keyword.operator.expression.explicit');
  expectScope('let strong = weak@upgrade', 'upgrade', 'keyword.operator.expression.explicit');
  expectScope('let old = place@exchange(value)', 'exchange', 'keyword.operator.expression.explicit');
  expectScope('first@swap(second@uniq)', 'swap', 'keyword.operator.expression.explicit');
  expectNoScope('let copied = shelf.clone', 'clone', 'keyword');
  expectScope('let pointer = address@raw/u8', 'raw', 'storage.modifier.semantics');
  expectScope('let wide = self@u128', 'u128', 'support.type.primitive');
  expectScope('let wide = self@u128', '@', 'keyword.operator.explicit');
});

test('colors operators and marks unavailable tokens', () => {
  expectScope('let a = b; c', ';', 'invalid.illegal.unavailable');
  expectScope('a && b || c', '&&', 'invalid.illegal.unavailable');
  expectScope('a && b || c', '||', 'invalid.illegal.unavailable');
  expectScope('func f() -> i32 => 1', '->', 'keyword.operator.arrow');
  expectScope('func f() -> i32 => 1', '=>', 'keyword.operator.arrow');
  expectScope('x <<= 2', '<<=', 'keyword.operator.assignment.compound');
  expectScope('x += 1', '+=', 'keyword.operator.assignment.compound');
  // `++` and `--` are no operators (SPEC F.2.1).
  expectNoScope('x++', '++', 'keyword.operator.increment');
  expectNoScope('x--', '--', 'keyword.operator.increment');
  expectScope('a != b', '!=', 'keyword.operator.comparison');
  expectScope('0..=5', '..=', 'keyword.operator.range');
  expectScope('a and not b or c', 'not', 'keyword.operator.expression.logical');
  expectScope('let x: i32? = null', '?', 'keyword.operator.optional');
  expectScope('let x: i32? = null', 'null', 'constant.language.null');
});

test('colors Kimi fenced code blocks in Markdown', () => {
  const document = 'Use `let` here.\n\n```kimi\nlet total = "a \\(b)"\n```\n\nAfter let.\n\n~~~ Kimi title\nfunc f()\n~~~\n';
  expectScope(document, 'let', 'meta.embedded.block.kimi', 1, markdown);
  expectScope(document, 'let', 'storage.type.binding', 1, markdown);
  expectScope(document, 'b', 'meta.embedded.line', 0, markdown);
  expectNoScope(document, 'let', 'storage', 0, markdown);
  expectNoScope(document, 'let', 'storage', 2, markdown);
  expectScope(document, 'func', 'storage.type.function', 0, markdown);
  expectScope(document, 'kimi', 'fenced_code.block.language', 0, markdown);
});

function kimiSources(directory: string): string[] {
  return readdirSync(directory, { withFileTypes: true, recursive: true })
    .filter(entry => entry.isFile() && entry.name.endsWith('.kimi'))
    .map(entry => path.join(entry.parentPath, entry.name))
    .sort();
}

test('detects constructs left open at the end of the source', () => {
  for (const source of ['"open', '"""\nopen""', '/* open', '"\\(open"', 'let total = 1']) {
    assert.equal(tokenize(kimi, source).closed, source === 'let total = 1', JSON.stringify(source));
  }
});

test('closes every construct and finds no unavailable token in valid sources', () => {
  const sources = ['src/Kimi/Library', 'docs/examples', 'tests/milestones', 'src/Benchmark/Kimi']
    .flatMap(directory => kimiSources(path.join(repositoryRoot, directory)));
  assert.ok(sources.length >= 70, `only ${sources.length} sources were found`);
  for (const source of sources) {
    const result = tokenize(kimi, readFileSync(source, 'utf8'));
    assert.ok(result.closed, `${source} ends inside a string or comment`);
    const invalid = result.tokens.find(token => hasScope(token, 'invalid'));
    assert.equal(invalid, undefined, invalid && `${source}:${invalid.line + 1}: ${describe(invalid)}`);
  }
});

test('closes every construct of the SPEC Kimi examples', () => {
  const blocks: { file: string; line: number; text: string }[] = [];
  for (const directory of ['docs/spec', 'docs/impl']) {
    for (const entry of readdirSync(path.join(repositoryRoot, directory), { withFileTypes: true, recursive: true })) {
      if (!entry.isFile() || !entry.name.endsWith('.md')) {
        continue;
      }
      const file = path.join(entry.parentPath, entry.name);
      const lines = readFileSync(file, 'utf8').split(/\r?\n/);
      for (let i = 0; i < lines.length; i++) {
        const fence = /^(\s*)```kimi\s*$/.exec(lines[i]);
        if (!fence) {
          continue;
        }
        const end = lines.findIndex((line, j) => j > i && line.trim() === '```');
        assert.notEqual(end, -1, `${file}:${i + 1}: unterminated fence`);
        blocks.push({ file, line: i + 2, text: lines.slice(i + 1, end).map(line => line.slice(fence[1].length)).join('\n') });
        i = end;
      }
    }
  }
  assert.ok(blocks.length >= 300, `only ${blocks.length} Kimi blocks were found`);
  for (const block of blocks) {
    assert.ok(tokenize(kimi, block.text).closed, `${block.file}:${block.line}: the example ends inside a string or comment`);
  }
});
