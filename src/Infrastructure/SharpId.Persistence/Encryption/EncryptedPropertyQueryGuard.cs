using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;

namespace SharpId.Persistence.Encryption;

/// <summary>Fails queries that would compare, sort or transform ciphertext instead of returning wrong rows.</summary>
internal sealed class EncryptedPropertyQueryGuard : IQueryExpressionInterceptor
{
    public static EncryptedPropertyQueryGuard Instance { get; } = new();

    public Expression QueryCompilationStarting(Expression queryExpression, QueryExpressionEventData eventData)
    {
        if (eventData.Context is not null)
        {
            new Visitor(eventData.Context.Model).Visit(queryExpression);
        }

        return queryExpression;
    }

    private sealed class Visitor(IModel model) : ExpressionVisitor
    {
        private static readonly HashSet<string> KeyOperators =
        [
            "OrderBy", "OrderByDescending", "ThenBy", "ThenByDescending", "GroupBy", "Join", "GroupJoin",
            "DistinctBy", "MinBy", "MaxBy", "Min", "Max", "ExceptBy", "IntersectBy", "UnionBy",
        ];

        protected override Expression VisitBinary(BinaryExpression node)
        {
            if (!IsNullConstant(node.Left) && !IsNullConstant(node.Right))
            {
                Reject(node.Left);
                Reject(node.Right);
            }

            return base.VisitBinary(node);
        }

        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            if (IsPropertyAccessor(node))
            {
                return node;
            }

            if (node.Object is not null)
            {
                Reject(node.Object);
            }

            foreach (var argument in node.Arguments)
            {
                Reject(argument);

                if (IsQueryOperator(node) && KeyOperators.Contains(node.Method.Name) && StripQuotes(argument) is LambdaExpression key)
                {
                    Reject(key.Body);
                }
            }

            return base.VisitMethodCall(node);
        }

        private static bool IsQueryOperator(MethodCallExpression node) =>
            node.Method.DeclaringType == typeof(Queryable) || node.Method.DeclaringType == typeof(Enumerable);

        private static bool IsPropertyAccessor(MethodCallExpression node) =>
            node.Method.DeclaringType == typeof(EF) && node.Method.Name == nameof(EF.Property);

        private static bool IsNullConstant(Expression expression) =>
            StripConvert(expression) is ConstantExpression { Value: null };

        private static Expression StripQuotes(Expression expression) =>
            expression is UnaryExpression { NodeType: ExpressionType.Quote } quote ? quote.Operand : expression;

        private static Expression StripConvert(Expression expression)
        {
            while (expression is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } convert)
            {
                expression = convert.Operand;
            }

            return expression;
        }

        private void Reject(Expression expression)
        {
            var property = FindEncryptedProperty(StripConvert(expression));

            if (property is not null)
            {
                throw new InvalidOperationException(
                    $"'{property.DeclaringType.ClrType.Name}.{property.Name}' is encrypted, so the database cannot compare, sort or transform it. Look it up through its blind index instead.");
            }
        }

        private IProperty? FindEncryptedProperty(Expression expression)
        {
            var (owner, name) = expression switch
            {
                MemberExpression { Expression: { } instance } member => (instance.Type, member.Member.Name),
                MethodCallExpression call when IsPropertyAccessor(call) && call.Arguments[1] is ConstantExpression { Value: string propertyName }
                    => (call.Arguments[0].Type, propertyName),
                _ => (null, null),
            };

            if (owner is null || name is null)
            {
                return null;
            }

            var property = model.FindEntityType(owner)?.FindProperty(name);

            return property is not null && FieldEncryptionExtensions.IsEncryptedProperty(property) ? property : null;
        }
    }
}
