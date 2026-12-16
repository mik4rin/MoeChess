using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace MoeChess.Common;

// Compile managed entry points while the loading screen covers first-use stalls.
internal sealed class ManagedCodeWarmup
{
	private static bool _completed;
	private IEnumerator<MethodBase> _methods;

	public ManagedCodeWarmup()
	{
		if (!_completed && RuntimeFeature.IsDynamicCodeSupported)
			_methods = EnumerateMethods().GetEnumerator();
	}

	public bool Step()
	{
		if (_methods == null) return true;
		long start = Stopwatch.GetTimestamp();
		do
		{
			if (!_methods.MoveNext())
			{
				_methods.Dispose();
				_methods = null;
				_completed = true;
				return true;
			}
			MethodBase method = _methods.Current;
			if (method.IsAbstract || method.ContainsGenericParameters || method.GetMethodBody() == null) continue;
			try
			{
				// Preparing a method does not execute constructors or gameplay callbacks.
				RuntimeHelpers.PrepareMethod(method.MethodHandle);
			}
			catch (NotSupportedException) { }
			catch (ArgumentException) { }
		} while (Stopwatch.GetElapsedTime(start).TotalMilliseconds < 4);
		return false;
	}

	private static IEnumerable<MethodBase> EnumerateMethods()
	{
		const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic
			| BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
		foreach (Type type in typeof(UnitBase).Assembly.GetTypes())
		{
			if (type.ContainsGenericParameters) continue;
			foreach (MethodInfo method in type.GetMethods(flags)) yield return method;
			foreach (ConstructorInfo constructor in type.GetConstructors(flags)) yield return constructor;
		}
	}
}
