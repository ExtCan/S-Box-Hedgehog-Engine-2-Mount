namespace HedgehogEngine2.Formats.Level;

// Usings after the namespace line: see DataReader.cs.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

/// <summary>Kind of a <see cref="LuaValue"/>.</summary>
public enum LuaValueKind
{
	Nil,
	Boolean,
	Number,
	String,
	Table,
}

/// <summary>
/// A constant from a Lua table constructor. Strings keep their raw bytes: the game's scripts are Shift-JIS (cp932),
/// which the sandbox cannot decode, so <see cref="Text"/> is exact only when <see cref="IsAscii"/> (non-ASCII
/// characters appear as U+FFFD there; decode <see cref="Raw"/> where a cp932 decoder exists).
/// </summary>
public sealed class LuaValue
{
	public static readonly LuaValue Nil = new( LuaValueKind.Nil );

	public LuaValueKind Kind { get; }
	public bool Boolean { get; }
	public double Number { get; }

	/// <summary>The string's bytes as stored (escapes resolved).</summary>
	public byte[] Raw { get; }

	/// <summary>The string as text: ASCII exact, other characters U+FFFD.</summary>
	public string Text { get; }

	public bool IsAscii { get; }
	public LuaTable Table { get; }

	LuaValue( LuaValueKind kind ) => Kind = kind;

	public LuaValue( bool value ) { Kind = LuaValueKind.Boolean; Boolean = value; }
	public LuaValue( double value ) { Kind = LuaValueKind.Number; Number = value; }
	public LuaValue( LuaTable table ) { Kind = LuaValueKind.Table; Table = table; }

	public LuaValue( byte[] raw )
	{
		Kind = LuaValueKind.String;
		Raw = raw;
		IsAscii = true;
		foreach ( byte b in raw ) IsAscii &= b < 0x80;
		Text = IsAscii ? Encoding.ASCII.GetString( raw ) : LuaTableParser.AsciiOrReplacement( raw );
	}

	public bool IsNil => Kind == LuaValueKind.Nil;

	/// <summary>The string text, or null for other kinds.</summary>
	public string AsString => Kind == LuaValueKind.String ? Text : null;

	/// <summary>The number, or null for other kinds.</summary>
	public double? AsNumber => Kind == LuaValueKind.Number ? Number : null;

	/// <summary>The number as an integer if it is one, else null.</summary>
	public int? AsInt => Kind == LuaValueKind.Number && Number == Math.Floor( Number ) && Math.Abs( Number ) <= int.MaxValue ? (int)Number : null;

	public override string ToString() => Kind switch
	{
		LuaValueKind.Nil => "nil",
		LuaValueKind.Boolean => Boolean ? "true" : "false",
		LuaValueKind.Number => Number.ToString( "R", CultureInfo.InvariantCulture ),
		LuaValueKind.String => "\"" + Text + "\"",
		_ => Table.ToString(),
	};
}

/// <summary>A Lua table built by a constructor: positional items and keyed fields, each in source order.</summary>
public sealed class LuaTable
{
	readonly List<LuaValue> items = new();
	readonly List<KeyValuePair<string, LuaValue>> fields = new();
	readonly Dictionary<string, LuaValue> byName = new( StringComparer.Ordinal );

	/// <summary>Positional values (<c>{ "a", "b" }</c>), 1-based in Lua, 0-based here.</summary>
	public IReadOnlyList<LuaValue> Items => items;

	/// <summary>Named fields (<c>name = value</c> or <c>["name"] = value</c>) in source order.</summary>
	public IReadOnlyList<KeyValuePair<string, LuaValue>> Fields => fields;

	internal void Add( LuaValue value ) => items.Add( value );

	internal void Set( string key, LuaValue value )
	{
		if ( byName.ContainsKey( key ) )
		{
			for ( int i = 0; i < fields.Count; i++ )
				if ( fields[i].Key == key ) fields[i] = new KeyValuePair<string, LuaValue>( key, value );
		}
		else fields.Add( new KeyValuePair<string, LuaValue>( key, value ) );
		byName[key] = value;
	}

	/// <summary>A named field, or <see cref="LuaValue.Nil"/>.</summary>
	public LuaValue this[string key] => key != null && byName.TryGetValue( key, out var v ) ? v : LuaValue.Nil;

	public bool Has( string key ) => key != null && byName.ContainsKey( key );

	/// <summary>The string items of a list field (<c>attrs = { "pointcloud", "autosave" }</c>); empty if absent.</summary>
	public string[] Strings( string key )
	{
		var table = this[key].Table;
		if ( table == null ) return Array.Empty<string>();
		var result = new List<string>( table.Items.Count );
		foreach ( var item in table.Items )
			if ( item.Kind == LuaValueKind.String ) result.Add( item.Text );
		return result.ToArray();
	}

	/// <summary>The number items of a list field; empty if absent.</summary>
	public double[] Numbers( string key )
	{
		var table = this[key].Table;
		if ( table == null ) return Array.Empty<double>();
		var result = new List<double>( table.Items.Count );
		foreach ( var item in table.Items )
			if ( item.Kind == LuaValueKind.Number ) result.Add( item.Number );
		return result.ToArray();
	}

	public override string ToString()
	{
		var sb = new StringBuilder( "{ " );
		foreach ( var item in items ) sb.Append( item ).Append( ", " );
		foreach ( var field in fields ) sb.Append( field.Key ).Append( " = " ).Append( field.Value ).Append( ", " );
		return sb.Append( '}' ).ToString();
	}
}

/// <summary>
/// A small parser for data-only Lua scripts: a sequence of <c>[local] name = value</c> statements whose values are
/// constants or table constructors (strings with escapes, long strings, decimal/hex numbers with unary minus, true,
/// false, nil, <c>{ ... }</c> with positional items, <c>name = v</c> and <c>[key] = v</c> fields, ',' or ';'
/// separators), with <c>--</c> and <c>--[[ ]]</c> comments. It works on bytes: Shift-JIS (cp932) text in comments and
/// strings is skipped as double-byte characters so its trail bytes (which can be '\', '[' or ']') are never taken as
/// syntax. Anything else (calls, operators, functions) is rejected with <see cref="InvalidDataException"/>.
/// </summary>
public static class LuaTableParser
{
	/// <summary>The global assignments of a script, by name (later assignments win), in first-assignment order.</summary>
	public static IReadOnlyList<KeyValuePair<string, LuaValue>> Parse( byte[] script )
	{
		if ( script == null ) throw new ArgumentNullException( nameof( script ) );
		var lexer = new Lexer( script );
		var result = new List<KeyValuePair<string, LuaValue>>();
		while ( true )
		{
			var token = lexer.Next();
			if ( token.Kind == TokenKind.End ) break;
			if ( token.Kind == TokenKind.Punct && token.Punct == ';' ) continue;
			if ( token.Kind == TokenKind.Name && token.Text == "local" ) token = lexer.Next();
			if ( token.Kind != TokenKind.Name ) throw lexer.Error( "expected a global assignment" );
			string name = token.Text;
			lexer.Expect( '=' );
			var value = ParseValue( lexer, lexer.Next(), 0 );
			int index = result.FindIndex( kv => kv.Key == name );
			if ( index >= 0 ) result[index] = new KeyValuePair<string, LuaValue>( name, value );
			else result.Add( new KeyValuePair<string, LuaValue>( name, value ) );
		}
		return result;
	}

	/// <summary>One global of a script, or <see cref="LuaValue.Nil"/>.</summary>
	public static LuaValue Global( IReadOnlyList<KeyValuePair<string, LuaValue>> globals, string name )
	{
		foreach ( var kv in globals )
			if ( kv.Key == name ) return kv.Value;
		return LuaValue.Nil;
	}

	static LuaValue ParseValue( Lexer lexer, Token token, int depth )
	{
		if ( depth > 64 ) throw lexer.Error( "tables nested deeper than 64" );
		switch ( token.Kind )
		{
			case TokenKind.String: return new LuaValue( token.Bytes );
			case TokenKind.Number: return new LuaValue( token.Number );
			case TokenKind.Name:
				return token.Text switch
				{
					"true" => new LuaValue( true ),
					"false" => new LuaValue( false ),
					"nil" => LuaValue.Nil,
					_ => throw lexer.Error( $"'{token.Text}' is not a constant (only data tables are supported)" ),
				};
			case TokenKind.Punct when token.Punct == '-':
			{
				var next = lexer.Next();
				if ( next.Kind != TokenKind.Number ) throw lexer.Error( "unary minus is only supported before a number" );
				return new LuaValue( -next.Number );
			}
			case TokenKind.Punct when token.Punct == '{':
				return new LuaValue( ParseTable( lexer, depth ) );
			default:
				throw lexer.Error( "expected a value" );
		}
	}

	static LuaTable ParseTable( Lexer lexer, int depth )
	{
		var table = new LuaTable();
		while ( true )
		{
			var token = lexer.Next();
			if ( token.Kind == TokenKind.Punct && token.Punct == '}' ) return table;

			if ( token.Kind == TokenKind.Punct && token.Punct == '[' )
			{
				var key = ParseValue( lexer, lexer.Next(), depth + 1 );
				lexer.Expect( ']' );
				lexer.Expect( '=' );
				var value = ParseValue( lexer, lexer.Next(), depth + 1 );
				if ( key.Kind == LuaValueKind.String ) table.Set( key.Text, value );
				else if ( key.Kind == LuaValueKind.Number ) table.Set( key.ToString(), value );
				else throw lexer.Error( "table keys must be strings or numbers" );
			}
			else if ( token.Kind == TokenKind.Name && lexer.PeekPunct( '=' ) )
			{
				lexer.Expect( '=' );
				table.Set( token.Text, ParseValue( lexer, lexer.Next(), depth + 1 ) );
			}
			else table.Add( ParseValue( lexer, token, depth + 1 ) );

			var separator = lexer.Next();
			if ( separator.Kind == TokenKind.Punct && separator.Punct == '}' ) return table;
			if ( separator.Kind != TokenKind.Punct || separator.Punct != ',' && separator.Punct != ';' )
				throw lexer.Error( "expected ',' or '}' in a table" );
		}
	}

	/// <summary>True for a Shift-JIS (cp932) lead byte: the next byte belongs to the same character.</summary>
	internal static bool IsCp932Lead( byte b ) => b >= 0x81 && b <= 0x9F || b >= 0xE0 && b <= 0xFC;

	/// <summary>ASCII bytes as characters, every other cp932 character as U+FFFD.</summary>
	internal static string AsciiOrReplacement( byte[] raw )
	{
		var sb = new StringBuilder( raw.Length );
		for ( int i = 0; i < raw.Length; i++ )
		{
			byte b = raw[i];
			if ( b < 0x80 ) { sb.Append( (char)b ); continue; }
			sb.Append( '\uFFFD' );
			if ( IsCp932Lead( b ) && i + 1 < raw.Length ) i++;
		}
		return sb.ToString();
	}

	enum TokenKind { End, Name, Number, String, Punct }

	readonly struct Token
	{
		public readonly TokenKind Kind;
		public readonly string Text;
		public readonly double Number;
		public readonly byte[] Bytes;
		public readonly char Punct;

		public Token( TokenKind kind, string text = null, double number = 0, byte[] bytes = null, char punct = '\0' )
		{
			Kind = kind;
			Text = text;
			Number = number;
			Bytes = bytes;
			Punct = punct;
		}
	}

	sealed class Lexer
	{
		readonly byte[] s;
		int pos;
		int line = 1;
		bool hasPeek;
		Token peeked;

		public Lexer( byte[] script )
		{
			s = script;
			// A UTF-8 byte order mark is not Lua syntax.
			if ( s.Length >= 3 && s[0] == 0xEF && s[1] == 0xBB && s[2] == 0xBF ) pos = 3;
		}

		public InvalidDataException Error( string message ) => new( $"lua line {line}: {message}" );

		public Token Next()
		{
			if ( hasPeek ) { hasPeek = false; return peeked; }
			return Scan();
		}

		public bool PeekPunct( char c )
		{
			if ( !hasPeek ) { peeked = Scan(); hasPeek = true; }
			return peeked.Kind == TokenKind.Punct && peeked.Punct == c;
		}

		public void Expect( char c )
		{
			var token = Next();
			if ( token.Kind != TokenKind.Punct || token.Punct != c ) throw Error( $"expected '{c}'" );
		}

		Token Scan()
		{
			while ( true )
			{
				if ( pos >= s.Length ) return new Token( TokenKind.End );
				byte c = s[pos];
				if ( c == '\n' ) { line++; pos++; continue; }
				if ( c <= ' ' ) { pos++; continue; }
				if ( c == '-' && pos + 1 < s.Length && s[pos + 1] == '-' )
				{
					pos += 2;
					int level = LongBracketLevel( pos );
					if ( level >= 0 ) { SkipLongBracket( level, null ); continue; }
					while ( pos < s.Length && s[pos] != '\n' ) pos++; // cp932 trail bytes are never '\n'
					continue;
				}
				if ( c == '"' || c == '\'' ) return new Token( TokenKind.String, bytes: QuotedString( c ) );
				if ( c == '[' )
				{
					int level = LongBracketLevel( pos );
					if ( level >= 0 )
					{
						var bytes = new List<byte>();
						SkipLongBracket( level, bytes );
						return new Token( TokenKind.String, bytes: bytes.ToArray() );
					}
				}
				if ( IsDigit( c ) || c == '.' && pos + 1 < s.Length && IsDigit( s[pos + 1] ) ) return NumberToken();
				if ( IsNameStart( c ) )
				{
					int start = pos;
					while ( pos < s.Length && (IsNameStart( s[pos] ) || IsDigit( s[pos] )) ) pos++;
					return new Token( TokenKind.Name, text: Encoding.ASCII.GetString( s, start, pos - start ) );
				}
				if ( c == '{' || c == '}' || c == '[' || c == ']' || c == '=' || c == ',' || c == ';' || c == '-' )
				{
					pos++;
					return new Token( TokenKind.Punct, punct: (char)c );
				}
				throw Error( $"unexpected byte 0x{c:X2}" );
			}
		}

		static bool IsDigit( byte c ) => c >= '0' && c <= '9';
		static bool IsNameStart( byte c ) => c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c == '_';
		static bool IsHex( byte c ) => IsDigit( c ) || c >= 'a' && c <= 'f' || c >= 'A' && c <= 'F';

		/// <summary>At "[", "[=", ...: the level of a long bracket "[==[" starting at <paramref name="at"/>, or -1.</summary>
		int LongBracketLevel( int at )
		{
			if ( at >= s.Length || s[at] != '[' ) return -1;
			int i = at + 1, level = 0;
			while ( i < s.Length && s[i] == '=' ) { level++; i++; }
			return i < s.Length && s[i] == '[' ? level : -1;
		}

		/// <summary>Skips "[==[ ... ]==]" from <see cref="pos"/>, optionally collecting the content.</summary>
		void SkipLongBracket( int level, List<byte> content )
		{
			pos += level + 2;
			// A newline right after the opening bracket is not part of the string.
			if ( pos < s.Length && s[pos] == '\r' ) pos++;
			if ( pos < s.Length && s[pos] == '\n' ) { pos++; line++; }
			while ( pos < s.Length )
			{
				byte c = s[pos];
				if ( c == ']' )
				{
					int i = pos + 1, eq = 0;
					while ( i < s.Length && s[i] == '=' ) { eq++; i++; }
					if ( eq == level && i < s.Length && s[i] == ']' ) { pos = i + 1; return; }
				}
				if ( c == '\n' ) line++;
				content?.Add( c );
				pos++;
				if ( IsCp932Lead( c ) && pos < s.Length ) { content?.Add( s[pos] ); pos++; }
			}
			throw Error( "unterminated long bracket" );
		}

		byte[] QuotedString( byte quote )
		{
			var bytes = new List<byte>();
			pos++;
			while ( true )
			{
				if ( pos >= s.Length || s[pos] == '\n' ) throw Error( "unterminated string" );
				byte c = s[pos++];
				if ( c == quote ) return bytes.ToArray();
				if ( IsCp932Lead( c ) && pos < s.Length ) { bytes.Add( c ); bytes.Add( s[pos++] ); continue; }
				if ( c != '\\' ) { bytes.Add( c ); continue; }
				if ( pos >= s.Length ) throw Error( "unterminated string" );
				byte e = s[pos++];
				switch ( (char)e )
				{
					case 'n': bytes.Add( (byte)'\n' ); break;
					case 't': bytes.Add( (byte)'\t' ); break;
					case 'r': bytes.Add( (byte)'\r' ); break;
					case 'a': bytes.Add( 7 ); break;
					case 'b': bytes.Add( 8 ); break;
					case 'f': bytes.Add( 12 ); break;
					case 'v': bytes.Add( 11 ); break;
					case '\\': case '"': case '\'': bytes.Add( e ); break;
					case '\n': bytes.Add( (byte)'\n' ); line++; break;
					case 'x':
						if ( pos + 2 > s.Length || !IsHex( s[pos] ) || !IsHex( s[pos + 1] ) ) throw Error( "bad \\x escape" );
						bytes.Add( (byte)int.Parse( Encoding.ASCII.GetString( s, pos, 2 ), NumberStyles.HexNumber, CultureInfo.InvariantCulture ) );
						pos += 2;
						break;
					case 'z':
						while ( pos < s.Length && s[pos] <= ' ' ) { if ( s[pos] == '\n' ) line++; pos++; }
						break;
					default:
						if ( !IsDigit( e ) ) throw Error( $"unknown escape \\{(char)e}" );
						int value = e - '0';
						for ( int k = 0; k < 2 && pos < s.Length && IsDigit( s[pos] ); k++ ) value = value * 10 + (s[pos++] - '0');
						if ( value > 255 ) throw Error( "decimal escape above 255" );
						bytes.Add( (byte)value );
						break;
				}
			}
		}

		Token NumberToken()
		{
			int start = pos;
			if ( s[pos] == '0' && pos + 1 < s.Length && (s[pos + 1] == 'x' || s[pos + 1] == 'X') )
			{
				pos += 2;
				int digits = pos;
				while ( pos < s.Length && IsHex( s[pos] ) ) pos++;
				if ( pos == digits ) throw Error( "bad hexadecimal number" );
				var hex = Encoding.ASCII.GetString( s, digits, pos - digits );
				if ( !ulong.TryParse( hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong value ) ) throw Error( "hexadecimal number too long" );
				return new Token( TokenKind.Number, number: value );
			}
			while ( pos < s.Length && (IsDigit( s[pos] ) || s[pos] == '.') ) pos++;
			if ( pos < s.Length && (s[pos] == 'e' || s[pos] == 'E') )
			{
				pos++;
				if ( pos < s.Length && (s[pos] == '+' || s[pos] == '-') ) pos++;
				while ( pos < s.Length && IsDigit( s[pos] ) ) pos++;
			}
			var text = Encoding.ASCII.GetString( s, start, pos - start );
			if ( !double.TryParse( text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number ) )
				throw Error( $"bad number '{text}'" );
			return new Token( TokenKind.Number, number: number );
		}
	}
}
