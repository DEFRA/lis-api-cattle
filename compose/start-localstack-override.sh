#!/bin/bash

export AWS_REGION=eu-west-2
export AWS_DEFAULT_REGION=eu-west-2
export AWS_ACCESS_KEY_ID=test
export AWS_SECRET_ACCESS_KEY=test

set -e

echo "Bootstrapping SQS setup..."

# Create SQS resources
queue_url=$(awslocal sqs create-queue  \
  --queue-name identity_service_helper_intake \
  --endpoint-url=http://localhost:4567 \
  --output text \
  --query 'QueueUrl')

echo "SQS Queue created: $queue_url"

sub_queue_url=$(awslocal sqs create-queue  \
  --queue-name submission_validation_queue \
  --endpoint-url=http://localhost:4567 \
  --output text \
  --query 'QueueUrl')

echo "SQS Submission Validation Queue created: $sub_queue_url"

# LREG-925: the registration bundle queue and its dead-letter queue. A bundle that fails 5 times moves to the DLQ.
# The visibility timeout must be longer than the worst-case processing time (Postgres plus every CTS attempt).
bundle_dlq_url=$(awslocal sqs create-queue \
  --queue-name lis_cattle_registration_bundle_dlq \
  --endpoint-url=http://localhost:4567 \
  --output text \
  --query 'QueueUrl')

bundle_dlq_arn=$(awslocal sqs get-queue-attributes \
  --queue-url "$bundle_dlq_url" \
  --endpoint-url=http://localhost:4567 \
  --attribute-name QueueArn \
  --output text \
  --query 'Attributes.QueueArn')

bundle_queue_url=$(awslocal sqs create-queue \
  --queue-name lis_cattle_registration_bundle \
  --endpoint-url=http://localhost:4567 \
  --attributes "{\"VisibilityTimeout\":\"300\",\"RedrivePolicy\":\"{\\\"deadLetterTargetArn\\\":\\\"$bundle_dlq_arn\\\",\\\"maxReceiveCount\\\":\\\"5\\\"}\"}" \
  --output text \
  --query 'QueueUrl')

echo "SQS Registration Bundle Queue created: $bundle_queue_url (dead-letter queue: $bundle_dlq_url)"

# LREG-1061: the move bundle queue, fed by POST /v1/moves, and its dead-letter queue. A bundle that fails 5 times
# moves to the DLQ. The visibility timeout must be longer than the worst-case time for every CTS attempt.
move_dlq_url=$(awslocal sqs create-queue \
  --queue-name lis_cattle_move_bundle_dlq \
  --endpoint-url=http://localhost:4567 \
  --output text \
  --query 'QueueUrl')

move_dlq_arn=$(awslocal sqs get-queue-attributes \
  --queue-url "$move_dlq_url" \
  --endpoint-url=http://localhost:4567 \
  --attribute-name QueueArn \
  --output text \
  --query 'Attributes.QueueArn')

move_queue_url=$(awslocal sqs create-queue \
  --queue-name lis_cattle_move_bundle \
  --endpoint-url=http://localhost:4567 \
  --attributes "{\"VisibilityTimeout\":\"300\",\"RedrivePolicy\":\"{\\\"deadLetterTargetArn\\\":\\\"$move_dlq_arn\\\",\\\"maxReceiveCount\\\":\\\"5\\\"}\"}" \
  --output text \
  --query 'QueueUrl')

echo "SQS Move Bundle Queue created: $move_queue_url (dead-letter queue: $move_dlq_url)"

# The cattle events topic: the births, deaths and moves LIS records. Each integration subscribes its own queue.
# CADS notifications: a notification CADS does not take is retried, and moves to the DLQ after 5 attempts.
events_topic_arn=$(awslocal sns create-topic \
  --name lis_cattle_events \
  --endpoint-url=http://localhost:4567 \
  --output text \
  --query 'TopicArn')

cads_dlq_url=$(awslocal sqs create-queue \
  --queue-name lis_cattle_cads_notifications_dlq \
  --endpoint-url=http://localhost:4567 \
  --output text \
  --query 'QueueUrl')

cads_dlq_arn=$(awslocal sqs get-queue-attributes \
  --queue-url "$cads_dlq_url" \
  --endpoint-url=http://localhost:4567 \
  --attribute-name QueueArn \
  --output text \
  --query 'Attributes.QueueArn')

cads_queue_url=$(awslocal sqs create-queue \
  --queue-name lis_cattle_cads_notifications \
  --endpoint-url=http://localhost:4567 \
  --attributes "{\"VisibilityTimeout\":\"60\",\"RedrivePolicy\":\"{\\\"deadLetterTargetArn\\\":\\\"$cads_dlq_arn\\\",\\\"maxReceiveCount\\\":\\\"5\\\"}\"}" \
  --output text \
  --query 'QueueUrl')

cads_queue_arn=$(awslocal sqs get-queue-attributes \
  --queue-url "$cads_queue_url" \
  --endpoint-url=http://localhost:4567 \
  --attribute-name QueueArn \
  --output text \
  --query 'Attributes.QueueArn')

awslocal sns subscribe \
  --topic-arn "$events_topic_arn" \
  --protocol sqs \
  --notification-endpoint "$cads_queue_arn" \
  --endpoint-url=http://localhost:4567

echo "SNS Cattle Events Topic created: $events_topic_arn, subscribed by $cads_queue_url (dead-letter queue: $cads_dlq_url)"

# The CTS queue: the births, deaths and moves to send to CTS, and the delayed messages that fetch CTS's results. A
# message CTS cannot take is retried, and moves to the DLQ after 5 attempts.
cts_dlq_url=$(awslocal sqs create-queue \
  --queue-name lis_cattle_cts_dlq \
  --endpoint-url=http://localhost:4567 \
  --output text \
  --query 'QueueUrl')

cts_dlq_arn=$(awslocal sqs get-queue-attributes \
  --queue-url "$cts_dlq_url" \
  --endpoint-url=http://localhost:4567 \
  --attribute-name QueueArn \
  --output text \
  --query 'Attributes.QueueArn')

cts_queue_url=$(awslocal sqs create-queue \
  --queue-name lis_cattle_cts \
  --endpoint-url=http://localhost:4567 \
  --attributes "{\"VisibilityTimeout\":\"120\",\"RedrivePolicy\":\"{\\\"deadLetterTargetArn\\\":\\\"$cts_dlq_arn\\\",\\\"maxReceiveCount\\\":\\\"5\\\"}\"}" \
  --output text \
  --query 'QueueUrl')

echo "SQS CTS Queue created: $cts_queue_url (dead-letter queue: $cts_dlq_url)"

# Get the SQS Queue ARN
queue_arn=$(awslocal sqs get-queue-attributes \
  --queue-url "$queue_url" \
  --endpoint-url=http://localhost:4567 \
  --attribute-name QueueArn \
  --output text \
  --query 'Attributes.QueueArn')

echo "SQS Queue ARN: $queue_arn"

sub_queue_arn=$(awslocal sqs get-queue-attributes \
  --queue-url "$sub_queue_url" \
  --endpoint-url=http://localhost:4567 \
  --attribute-name QueueArn \
  --output text \
  --query 'Attributes.QueueArn')

echo "SQS Submission Validation Queue ARN: $sub_queue_arn"

# Create SNS Topics
topic_arn=$(awslocal sns create-topic \
  --name ls_keeper_data_import_complete \
  --endpoint-url=http://localhost:4567 \
  --output text \
  --query 'TopicArn')

echo "SNS Topic created: $topic_arn"

sub_topic_arn=$(awslocal sns create-topic \
  --name submission_validation_topic \
  --endpoint-url=http://localhost:4567 \
  --output text \
  --query 'TopicArn')

echo "SNS Submission Validation Topic created: $sub_topic_arn"

# Check if jq is installed
if ! command -v jq &> /dev/null; then
    echo "jq is not installed. Installing jq..."
    apk add --no-cache jq 2>/dev/null || apt-get update && apt-get install -y jq 2>/dev/null || yum install -y jq
fi

# Construct the policy JSON inline with escaped quotes
policy_json=$(cat <<EOF
{
  "Version": "2012-10-17",
  "Statement": [
    {
      "Effect": "Allow",
      "Principal": "*",
      "Action": "sqs:SendMessage",
      "Resource": "$queue_arn",
      "Condition": {
        "ArnEquals": {
          "aws:SourceArn": "$topic_arn"
        }
      }
    }
  ]
}
EOF
)

# Set SQS policy - escape the JSON properly
policy_escaped=$(echo "$policy_json" | jq -c | sed 's/"/\\"/g')
awslocal sqs set-queue-attributes \
  --queue-url "$queue_url" \
  --endpoint-url=http://localhost:4567 \
  --attributes "{\"Policy\": \"$policy_escaped\"}"

# Subscribe the Queue to the Topic
awslocal sns subscribe \
  --topic-arn "$topic_arn" \
  --protocol sqs \
  --notification-endpoint "$queue_arn" \
  --endpoint-url=http://localhost:4567

echo "SNS Topic subscription complete"

echo "Bootstrapping Complete"
